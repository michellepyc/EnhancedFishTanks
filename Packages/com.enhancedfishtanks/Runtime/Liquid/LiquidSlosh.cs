using System;
using EnhancedFishtanks.Tank;
using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// Owns the liquid's free surface for one tank: where it is (fill level) and how it moves as the tank moves
    /// (slosh). Publishes the mean surface as an <see cref="IWaterSurface"/>.
    /// </summary>
    /// <remarks>
    /// Each frame (-100, after <see cref="TankMotionState"/> at -200): solve the volume-keeping rest level for the
    /// current tilt, find the free surface's frame, step the sloshing modes along its two axes from the tank's
    /// motion, soft-limit what is shown so the surface stays inside the container, and publish the mean plane.
    /// What differs between a box and a cup or bottle lives in <see cref="SloshShape"/>; one axis of modes is a
    /// <see cref="SloshAxis"/>. <see cref="SurfaceHeightOffset"/> samples the full wavy surface.
    /// Walkthrough: Documentation~/Physics.md §6.
    /// </remarks>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TankMotionState))]
    public sealed class LiquidSlosh : MonoBehaviour, IWaterSurface
    {
        [Tooltip("How full the tank is, from 0 (empty) to 1 (full), measured along world up.")]
        [SerializeField]
        [Range(0f, 1f)]
        private float _fillLevel01 = 0.8f;

        [Tooltip("The liquid in this tank (viscosity and look). If empty, Kinematic Viscosity below is used.")]
        [SerializeField]
        private LiquidPreset _preset;

        [Tooltip("Kinematic viscosity ν in m²/s (water ≈ 1e-6), used only when no preset is assigned.")]
        [SerializeField]
        private float _kinematicViscosity = SloshMath.WaterKinematicViscosity;

        [Tooltip("Game-feel damping ratio added to the physical viscous damping. Stands in for dissipation the " +
                 "formulas omit (surface tension, contact line) so small sway fades out.")]
        [SerializeField]
        private float _residualDampingRatio = 0.05f;

        [Tooltip("How fast damping grows with slosh amplitude (run-up and breaking at the walls). 0 = linear theory.")]
        [SerializeField]
        private float _amplitudeDamping = 8f;

        [Tooltip("Heuristic strength of slosh driven by the tank's angular acceleration (0 disables it).")]
        [SerializeField]
        private float _rotationCoupling = 0.5f;

        [Tooltip("Largest surface tilt, in degrees; slopes approach it smoothly and never exceed it. The surface is " +
                 "also limited so it never leaves the container.")]
        [SerializeField]
        private float _maxSlopeDegrees = 20f;

        // The container (box or lathe) and its motion.
        private SloshShape _shape;
        private TankMotionState _motion;

        private bool _hasLoggedMissingReference;
        private bool _hasLoggedNonFinite;

        // The modes along the free surface's two horizontal axes, and the liquid's volume and levels.
        private readonly SloshAxis _axisX = new SloshAxis();
        private readonly SloshAxis _axisZ = new SloshAxis();
        private readonly LiquidLevel _liquid = new LiquidLevel();

        // This frame: the rest level and lowest level (along world up from the container's origin), the depth
        // between them, and the free surface's frame.
        private double _surfaceLevel;
        private double _bottomLevel;
        private float _depth;
        private FreeSurface _surface = new FreeSurface
        {
            AxisX = Vector3.right,
            AxisZ = Vector3.forward,
            HalfX = 0.5f,
            HalfZ = 0.5f
        };

        // Viscous levelling: the surface normal a very thick liquid still holds, in the container's frame (so it
        // turns with the container), and the first-mode amplitudes that show its lean this frame.
        private Vector3 _leanLocal = Vector3.up;
        private bool _hasLean;
        private float _leanX;
        private float _leanZ;

        /// <inheritdoc />
        public Plane SurfacePlane { get; private set; } = new Plane(Vector3.up, 0f);

        /// <summary>
        /// The rest surface point: above the container centre, at the fill height (world space). The sloshing
        /// surface oscillates about the level plane through this point.
        /// </summary>
        public Vector3 SurfacePoint { get; private set; }

        /// <summary>Unit normal of the mean (best-fit) surface plane, pointing out of the liquid (world space).</summary>
        public Vector3 SurfaceNormal => SurfacePlane.normal;

        /// <inheritdoc />
        public float FillLevel01
        {
            get => _fillLevel01;
            set
            {
                _fillLevel01 = Mathf.Clamp01(value);
                _liquid.SetFill01(_fillLevel01);
            }
        }

        /// <summary>The liquid in this tank, or null to use <see cref="KinematicViscosity"/> directly.</summary>
        public LiquidPreset Preset
        {
            get => _preset;
            set => _preset = value;
        }

        /// <summary>
        /// Kinematic viscosity ν of the liquid (m²/s): the preset's value when a preset is assigned. Setting it
        /// changes the fallback used without a preset.
        /// </summary>
        public float KinematicViscosity
        {
            get => _preset != null ? _preset.KinematicViscosity : _kinematicViscosity;
            set => _kinematicViscosity = ClampViscosity(value);
        }

        /// <summary>
        /// Displayed amplitudes (m) of the four X modes (box: m = 1, 3, 5, 7; lathe: cylinder modes n = 1..4), after
        /// the soft limits. Read by the renderer.
        /// </summary>
        public Vector4 ModeAmplitudesX { get; private set; }

        /// <summary>Displayed amplitudes (m) of the four Z modes, after the soft limits.</summary>
        public Vector4 ModeAmplitudesZ { get; private set; }

        /// <summary>
        /// Volume of liquid in the container (m³): the inner volume below the fill height of the upright container.
        /// Kept constant when the container tilts; changed only by <see cref="AddLiquid"/> and
        /// <see cref="RemoveLiquid"/> (pouring) or by setting <see cref="FillLevel01"/>.
        /// </summary>
        public float LiquidVolume => (float)_liquid.Volume;

        /// <summary>Inner volume of the container (m³): what it holds when full.</summary>
        public float MaximumVolume => _shape == null ? 0f : (float)_shape.VolumeShape().MaximumVolume;

        /// <summary>
        /// Pours <paramref name="volume"/> (m³) of liquid in, up to full.
        /// Returns the volume actually taken; the rest would overflow. The surface rises at the next update.
        /// </summary>
        public float AddLiquid(float volume)
        {
            if (!(volume > 0f))
            {
                return 0f;
            }

            float taken = (float)_liquid.Add(volume);
            _fillLevel01 = _liquid.Fill01;
            return taken;
        }

        /// <summary>
        /// Takes <paramref name="volume"/> (m³) of liquid out (pouring it out of an opening), down to empty. Returns
        /// the volume actually removed. The surface falls at the next update.
        /// </summary>
        public float RemoveLiquid(float volume)
        {
            if (!(volume > 0f))
            {
                return 0f;
            }

            float removed = (float)_liquid.Remove(volume);
            _fillLevel01 = _liquid.Fill01;
            return removed;
        }

        /// <summary>
        /// Resting liquid (m³) above the world height <paramref name="worldHeight"/>: what would run out over a level
        /// edge at that height, for the current pose. Level heights are measured from the container's origin along
        /// world up, so this needs no conversion into the container's frame.
        /// </summary>
        public float LiquidAbove(float worldHeight)
        {
            return _shape == null ? 0f : (float)_liquid.LiquidAbove(worldHeight - _shape.Transform.position.y);
        }

        /// <summary>The liquid's lowest point (world space): the container's lowest point for this pose.</summary>
        public Vector3 BottomPoint { get; private set; }

        /// <summary>
        /// The free surface's frame, packed for the shaders: (x, z of the horizontal slosh axis X, half-width of the
        /// surface along X, half-width along Z) in metres. Axis Z is axis X turned 90° about world up.
        /// </summary>
        public Vector4 SurfaceFrame => new Vector4(_surface.AxisX.x, _surface.AxisX.z, _surface.HalfX, _surface.HalfZ);

        /// <summary>
        /// The free surface's centre, packed for the shaders: (world x, world z, a lathed container's surface radius,
        /// 0). Mode shapes are measured from this point.
        /// </summary>
        public Vector4 SurfaceCentre => new Vector4(_surface.Centre.x, _surface.Centre.z, _surface.Radius, 0f);

        /// <inheritdoc />
        public event Action<IWaterSurface> SurfaceUpdated;

        /// <inheritdoc />
        public float SignedDepth(Vector3 worldPosition)
        {
            // GetDistanceToPoint is positive on the normal's side (above the liquid); depth is the opposite.
            return -SurfacePlane.GetDistanceToPoint(worldPosition);
        }

        /// <summary>
        /// Height (m) of the actual sloshing surface above the level rest plane at the horizontal position of
        /// <paramref name="worldPosition"/>: η = Σ βₘψₘ(x) + Σ βₙψₙ(z). The same surface the shaders draw; it can
        /// differ from <see cref="SurfacePlane"/> by a few centimetres in a hard slosh.
        /// </summary>
        public float SurfaceHeightOffset(Vector3 worldPosition)
        {
            if (_shape == null)
            {
                return 0f;
            }

            // Coordinates along the surface's horizontal slosh axes, measured from its centre.
            Vector3 offset = worldPosition - _surface.Centre;
            return _shape.Height(_surface, ModeAmplitudesX, ModeAmplitudesZ, Vector3.Dot(offset, _surface.AxisX),
                Vector3.Dot(offset, _surface.AxisZ));
        }

        /// <summary>
        /// Puts the liquid back at rest (level, no motion) and recomputes the surface from the tank's current pose.
        /// Called automatically when the tank's motion is reset (e.g. after a teleport).
        /// </summary>
        public void ResetSlosh()
        {
            _axisX.Clear();
            _axisZ.Clear();
            _hasLean = false;
            if (_shape != null)
            {
                UpdateSurface(0f);
            }
        }

        private void Awake()
        {
            _shape = SloshShape.For(this);
            _motion = GetComponent<TankMotionState>();
            if (_shape == null || _motion == null)
            {
                if (!_hasLoggedMissingReference)
                {
                    Debug.LogError("LiquidSlosh needs a BoxTankVolume or LatheTankVolume and a TankMotionState on the " +
                                   "same GameObject.", this);
                    _hasLoggedMissingReference = true;
                }

                _shape = null;
                enabled = false;
                return;
            }

            // Valid from the first frame, before any Update has run.
            _liquid.SetFill01(_fillLevel01);
            UpdateSurface(0f);
        }

        private void OnEnable()
        {
            if (_motion != null)
            {
                _motion.MotionReset += HandleMotionReset;
            }
        }

        private void OnDisable()
        {
            if (_motion != null)
            {
                _motion.MotionReset -= HandleMotionReset;
            }
        }

        private void HandleMotionReset(TankMotionState motion)
        {
            ResetSlosh();
        }

        private void Update()
        {
            float deltaTime = Time.deltaTime;
            UpdateSurface(deltaTime > 0f ? deltaTime : 0f);
            SurfaceUpdated?.Invoke(this);
        }

        /// <summary>Places the surface and, for a positive time step, advances the slosh.</summary>
        private void UpdateSurface(float deltaTime)
        {
            Transform container = _shape.Transform;
            Quaternion rotation = container.rotation;

            // 1. Rest level: keeps the liquid's volume (solved only when the pose or fill changed).
            _liquid.Update(rotation, _shape.VolumeShape());
            _surfaceLevel = _liquid.RestLevel;
            _bottomLevel = _liquid.LevelMin;
            _depth = (float)(_surfaceLevel - _bottomLevel);

            // 2. The free surface: the two horizontal directions it sloshes along and its size along them.
            HorizontalAxes(rotation, out Vector3 axisX, out Vector3 axisZ);
            _surface = _shape.Frame(_surfaceLevel, _liquid.UpLocal, axisX, axisZ);
            var point = new Vector3(_surface.AxisPoint.x, container.position.y + (float)_surfaceLevel,
                _surface.AxisPoint.z);
            var bottomPoint = new Vector3(point.x, container.position.y + (float)_bottomLevel, point.z);

            // 3. This frame's modes, sized to the actual free surface.
            float lengthX = _shape.ModeLength(_surface, true);
            float lengthZ = _shape.ModeLength(_surface, false);
            float viscosity = KinematicViscosity;
            _shape.UpdateModes(_axisX, lengthX, lengthZ, _depth, viscosity);
            _shape.UpdateModes(_axisZ, lengthZ, lengthX, _depth, viscosity);

            // 4. Step them with the tank's motion, and let a liquid too thick to slosh lag behind a tilt.
            if (deltaTime > 0f)
            {
                Advance(deltaTime, rotation, axisX, axisZ, lengthX, lengthZ);
            }

            Lean(deltaTime, rotation, axisX, axisZ, lengthX, lengthZ, viscosity);

            // 5. Soft limits on the displayed surface (the simulated state is left untouched):
            // - steepness: the slosh's slope bound Σ|βₘ|·max|ψₘ|·kₘ over both axes stays below tan(_maxSlopeDegrees);
            //   a thick liquid's lean is exempt, so it can follow the container's tilt;
            // - headroom: the rise bound Σ|βₘ|·max|ψₘ| of slosh and lean together stays below the gap from the fill
            //   level to the top and to the floor, so the container never cuts the surface off.
            float rise = (Mathf.Abs(_leanX) + Mathf.Abs(_leanZ)) * _shape.ShapeMaximum(0);
            float steepness = 0f;
            for (int i = 0; i < _axisX.Count; i++)
            {
                float shapeMaximum = _shape.ShapeMaximum(i);
                float x = Mathf.Abs(_axisX.Amplitude(i));
                float z = Mathf.Abs(_axisZ.Amplitude(i));
                rise += (x + z) * shapeMaximum;
                steepness += shapeMaximum * (x * _shape.Wavenumber(lengthX, i) + z * _shape.Wavenumber(lengthZ, i));
            }

            float headroom = (float)Math.Min(_liquid.LevelMax - _surfaceLevel, _surfaceLevel - _bottomLevel);
            float roomScale = SloshMath.SoftLimitScale(rise, Mathf.Max(headroom, 1e-4f));
            float sloshScale = Mathf.Min(roomScale,
                SloshMath.SoftLimitScale(steepness, Mathf.Tan(_maxSlopeDegrees * Mathf.Deg2Rad)));

            // 6. Publish: the displayed amplitudes and the least-squares mean plane of the modal surface.
            Vector4 amplitudesX = Vector4.zero;
            Vector4 amplitudesZ = Vector4.zero;
            float slopeX = 0f;
            float slopeZ = 0f;
            for (int i = 0; i < _axisX.Count; i++)
            {
                // The lean is the extra first-mode amplitude of a thick liquid.
                amplitudesX[i] = sloshScale * _axisX.Amplitude(i) + (i == 0 ? roomScale * _leanX : 0f);
                amplitudesZ[i] = sloshScale * _axisZ.Amplitude(i) + (i == 0 ? roomScale * _leanZ : 0f);
                slopeX += amplitudesX[i] * _shape.MeanSlopeFactor(lengthX, i);
                slopeZ += amplitudesZ[i] * _shape.MeanSlopeFactor(lengthZ, i);
            }

            // A positive slope rises towards +axis, so the normal leans the other way: n ∝ up − s_x·x̂_h − s_z·ẑ_h.
            Vector3 normal = (Vector3.up - slopeX * axisX - slopeZ * axisZ).normalized;

            if (!MotionMath.IsFinite(point) || !MotionMath.IsFinite(normal) || !MotionMath.IsFinite(amplitudesX) ||
                !MotionMath.IsFinite(amplitudesZ))
            {
                if (!_hasLoggedNonFinite)
                {
                    Debug.LogWarning("LiquidSlosh produced a non-finite surface; the slosh was reset.", this);
                    _hasLoggedNonFinite = true;
                }

                // Rest state: level surface. The last valid point is kept if even the pose is invalid.
                _axisX.Clear();
                _axisZ.Clear();
                _hasLean = false;
                amplitudesX = Vector4.zero;
                amplitudesZ = Vector4.zero;
                normal = Vector3.up;
                if (!MotionMath.IsFinite(point))
                {
                    point = SurfacePoint;
                }

                if (!MotionMath.IsFinite(bottomPoint))
                {
                    bottomPoint = BottomPoint;
                }
            }

            ModeAmplitudesX = amplitudesX;
            ModeAmplitudesZ = amplitudesZ;
            SurfacePoint = point;
            BottomPoint = bottomPoint;
            SurfacePlane = new Plane(normal, SurfacePoint);
        }

        /// <summary>
        /// Viscous levelling (Documentation~/Physics.md §3): a liquid too thick to slosh first turns with its
        /// container, then flows level over <see cref="SloshDamping.LevellingTime"/> along each axis. Only the room
        /// in the container limits the lean (step 5), not the max slope; it is shown as extra first-mode amplitude,
        /// so the volume is kept. Water and oil level within microseconds, so for them the lean is zero.
        /// </summary>
        private void Lean(float deltaTime, Quaternion rotation, Vector3 axisX, Vector3 axisZ, float lengthX,
            float lengthZ, float viscosity)
        {
            if (!_hasLean)
            {
                _leanLocal = _liquid.UpLocal;
                _hasLean = true;
            }

            // The held normal, which turned with the container since last frame, as slopes against the level
            // (n ∝ up − s_x·x̂_h − s_z·ẑ_h); a normal tipped past horizontal is caught by the 85° hold below.
            Vector3 normal = rotation * _leanLocal;
            float height = Mathf.Max(normal.y, 1e-3f);
            float slopeX = -Vector3.Dot(normal, axisX) / height;
            float slopeZ = -Vector3.Dot(normal, axisZ) / height;
            // The lean angle decays towards level (decaying the slope instead would barely move a steep surface);
            // beyond 85° it is held at 85°, a surface standing on end. The headroom limit in step 5 keeps what is
            // shown inside the container.
            float angleX = Mathf.Min(Mathf.Atan(Mathf.Abs(slopeX)), 85f * Mathf.Deg2Rad);
            float angleZ = Mathf.Min(Mathf.Atan(Mathf.Abs(slopeZ)), 85f * Mathf.Deg2Rad);
            if (deltaTime > 0f)
            {
                angleX *= Mathf.Exp(-deltaTime / Mathf.Max(LevellingTime(lengthX, viscosity), 1e-6f));
                angleZ *= Mathf.Exp(-deltaTime / Mathf.Max(LevellingTime(lengthZ, viscosity), 1e-6f));
            }

            slopeX = Mathf.Sign(slopeX) * Mathf.Tan(angleX);
            slopeZ = Mathf.Sign(slopeZ) * Mathf.Tan(angleZ);
            _leanLocal = Quaternion.Inverse(rotation) * (Vector3.up - slopeX * axisX - slopeZ * axisZ).normalized;

            float factorX = _shape.MeanSlopeFactor(lengthX, 0);
            float factorZ = _shape.MeanSlopeFactor(lengthZ, 0);
            _leanX = Mathf.Abs(factorX) > 1e-6f ? slopeX / factorX : 0f;
            _leanZ = Mathf.Abs(factorZ) > 1e-6f ? slopeZ / factorZ : 0f;
        }

        /// <summary>Levelling time constant (s) along an axis of this length.</summary>
        private float LevellingTime(float length, float viscosity)
        {
            return SloshDamping.LevellingTime(viscosity, _shape.Wavenumber(length, 0), _depth);
        }

        /// <summary>Steps every mode over one frame from the tank's measured motion.</summary>
        private void Advance(float deltaTime, Quaternion rotation, Vector3 axisX, Vector3 axisZ, float lengthX,
            float lengthZ)
        {
            // Driving acceleration along each horizontal axis (m/s²): the exact velocity change measured this frame
            // spread over the frame, so no impulse is lost and no filter lag is added.
            Vector3 acceleration = _motion.LinearVelocityChange / deltaTime;
            float drivingX = Vector3.Dot(acceleration, axisX);
            float drivingZ = Vector3.Dot(acceleration, axisZ);

            // Heuristic rotation coupling, in the tank's own frame. A point at height d above the centre of a body
            // rotating about local Z with angular acceleration α_z accelerates by −d·α_z along local X (Unity's
            // left-handed rotation takes +Y towards −X); about local X it accelerates by +d·α_x along local Z.
            // Rotation about the vertical axis does not drive slosh.
            Vector3 localAngularAcceleration = Quaternion.Inverse(rotation) * (_motion.AngularVelocityChange / deltaTime);
            drivingX -= SloshMath.RotationCoupling(_rotationCoupling, _depth, localAngularAcceleration.z);
            drivingZ += SloshMath.RotationCoupling(_rotationCoupling, _depth, localAngularAcceleration.x);

            _axisX.Advance(drivingX, _residualDampingRatio, _amplitudeDamping, lengthX, deltaTime);
            _axisZ.Advance(drivingZ, _residualDampingRatio, _amplitudeDamping, lengthZ, deltaTime);
        }

        /// <summary>
        /// The two horizontal slosh axes: the tank's local X projected onto the horizontal plane, and the horizontal
        /// direction at right angles to it (X × up, which is the projected Z for a tank tilted about one axis). If X
        /// is (nearly) vertical, the projected Z is used and X rebuilt from it. Always a right-angled unit pair.
        /// </summary>
        private static void HorizontalAxes(Quaternion rotation, out Vector3 axisX, out Vector3 axisZ)
        {
            Vector3 x = Vector3.ProjectOnPlane(rotation * Vector3.right, Vector3.up);
            const float minimumSquaredLength = 1e-6f;

            if (x.sqrMagnitude < minimumSquaredLength)
            {
                axisZ = Vector3.ProjectOnPlane(rotation * Vector3.forward, Vector3.up).normalized;
                // up × forward = right.
                axisX = Vector3.Cross(Vector3.up, axisZ);
                return;
            }

            axisX = x.normalized;
            // Unity is left-handed: right × up = forward.
            axisZ = Vector3.Cross(axisX, Vector3.up);
        }

        private static float ClampViscosity(float value)
        {
            // Zero viscosity would mean no viscous damping at all; 1 m²/s is far beyond any pourable liquid and the
            // damping clamp has long saturated there.
            return Mathf.Clamp(value, 1e-8f, 1f);
        }

        private void OnValidate()
        {
            // Fill is a fraction of the container's height range. An Inspector edit replaces the liquid; any other
            // edit leaves a poured (exact) volume alone.
            _fillLevel01 = Mathf.Clamp01(_fillLevel01);
            if (_fillLevel01 != _liquid.Fill01)
            {
                _liquid.SetFill01(_fillLevel01);
            }
            // See ClampViscosity.
            _kinematicViscosity = ClampViscosity(_kinematicViscosity);
            // A game-feel damping ratio is non-negative; past 2 it would make water critically damped and dead.
            _residualDampingRatio = Mathf.Clamp(_residualDampingRatio, 0f, 2f);
            // 0 is pure linear theory; beyond 50 even a small slosh would be killed in one swing.
            _amplitudeDamping = Mathf.Clamp(_amplitudeDamping, 0f, 50f);
            // 0 disables the heuristic; beyond 2 rotation would dominate translation unrealistically.
            _rotationCoupling = Mathf.Clamp(_rotationCoupling, 0f, 2f);
            // Below 1° the liquid could barely move; at 89° tan() explodes and the surface could stand vertical.
            _maxSlopeDegrees = Mathf.Clamp(_maxSlopeDegrees, 1f, 89f);
        }

        private void OnDrawGizmosSelected()
        {
            if (_shape == null)
            {
                // Edit mode: look the container up for drawing only.
                _shape = SloshShape.For(this);
                if (_shape == null)
                {
                    return;
                }
            }

            Transform container = _shape.Transform;
            Vector3 center = _shape.Centre;
            if (!Application.isPlaying)
            {
                _liquid.SetFill01(_fillLevel01);
            }

            _liquid.Update(container.rotation, _shape.VolumeShape());
            Vector3 point = Application.isPlaying
                ? SurfacePoint
                : new Vector3(center.x, container.position.y + (float)_liquid.RestLevel, center.z);
            Vector3 normal = Application.isPlaying ? SurfaceNormal : Vector3.up;

            // Cyan: the mean surface plane as a square sized to the surface (in edit mode, the container footprint).
            float size = Application.isPlaying ? 2f * Mathf.Max(_surface.HalfX, _surface.HalfZ) : _shape.Footprint;
            Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.8f);
            Gizmos.matrix = Matrix4x4.TRS(point, Quaternion.FromToRotation(Vector3.up, normal), Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(size, 0f, size));
            Gizmos.matrix = Matrix4x4.identity;

            // White: the fill point and the mean normal.
            Gizmos.color = Color.white;
            Gizmos.DrawWireSphere(point, 0.015f);
            Gizmos.DrawLine(point, point + 0.15f * normal);

            if (!Application.isPlaying)
            {
                return;
            }

            // Yellow: the actual modal surface profile along the surface's X axis through its centre.
            Gizmos.color = Color.yellow;
            const int segments = 24;
            Vector3 previous = Vector3.zero;
            for (int i = 0; i <= segments; i++)
            {
                float x = (i / (float)segments - 0.5f) * 2f * _surface.HalfX;
                Vector3 onPlane = new Vector3(_surface.Centre.x, point.y, _surface.Centre.z) + _surface.AxisX * x;
                Vector3 sample = onPlane + Vector3.up * SurfaceHeightOffset(onPlane);
                if (i > 0)
                {
                    Gizmos.DrawLine(previous, sample);
                }

                previous = sample;
            }
        }
    }
}
