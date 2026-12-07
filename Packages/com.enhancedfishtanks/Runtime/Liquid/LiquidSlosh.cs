using System;
using EnhancedFishtanks.Tank;
using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// Owns the liquid's free surface for one tank: where it is (fill level) and how it tilts as the tank moves
    /// (slosh). Publishes the result as an <see cref="IWaterSurface"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every frame (execution order -100, after <see cref="TankMotionState"/> has measured the tank at -200):
    /// </para>
    /// <list type="number">
    /// <item>The surface point P is placed at the fill level between the container's lowest and highest points.
    /// This is not volume-preserving when the tank is tilted (exact for a box at 50 % by symmetry); see the
    /// write-up's limitations section.</item>
    /// <item>The measured acceleration is projected onto the tank's two horizontal axes, and each axis' surface
    /// slope is advanced with the first-mode slosh model in <see cref="SloshMath"/>: natural frequency from the
    /// tank length and liquid depth. Damping per axis is the sum of the physical viscous damping (Keulegan's
    /// boundary-layer formula plus bulk dissipation, from the liquid's viscosity and the tank's size), a small
    /// residual game-feel term, and a term growing with slosh amplitude that stands for run-up and wave breaking.
    /// Big sloshes therefore die within a swing or two while small sway lingers briefly, as in real tanks.</item>
    /// <item>The surface normal tilts by the slopes: n = normalize(up − s_x·x̂_h − s_z·ẑ_h), where x̂_h, ẑ_h are
    /// the tank's X and Z axes projected onto the horizontal plane. The slopes are soft-clamped twice: to a
    /// maximum tilt angle, and so the surface's highest corner never rises past the top of the container (or
    /// sinks below its floor), which keeps the sloshing surface whole and volume-neutral.</item>
    /// </list>
    /// <para>
    /// The plane is the mean surface. The renderer draws the first sloshing mode's actual shape, which for a
    /// rectangular tank is a sine across the tank (η ∝ sin(πx/L)) meeting the walls at the plane's heights; it
    /// deviates from the plane by at most about 0.1·|s|·L in between.
    /// </para>
    /// <para>
    /// The plane exposed through <see cref="SurfacePlane"/> is the physical mean surface; cosmetic ripples drawn by
    /// the shader are not included. Every tank owns its own state, so shaking one tank never affects another.
    /// </para>
    /// </remarks>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxTankVolume))]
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
                 "formulas omit (surface tension, contact line, higher modes) so small sway fades out.")]
        [SerializeField]
        private float _residualDampingRatio = 0.05f;

        [Tooltip("How fast damping grows with slosh amplitude (run-up and breaking at the walls). 0 = linear theory.")]
        [SerializeField]
        private float _amplitudeDamping = 8f;

        [Tooltip("Heuristic strength of slosh driven by the tank's angular acceleration (0 disables it).")]
        [SerializeField]
        private float _rotationCoupling = 0.5f;

        [Tooltip("Largest surface tilt, in degrees; slopes approach it smoothly and never exceed it. The tilt is " +
                 "also limited so the surface never leaves the container.")]
        [SerializeField]
        private float _maxSlopeDegrees = 20f;

        private BoxTankVolume _box;
        private TankMotionState _motion;
        private bool _hasLoggedMissingReference;
        private bool _hasLoggedNonFinite;

        // Slosh state along the tank's (horizontally projected) X and Z axes.
        private SloshAxisState _axisX;
        private SloshAxisState _axisZ;

        /// <inheritdoc />
        public Plane SurfacePlane { get; private set; } = new Plane(Vector3.up, 0f);

        /// <summary>A point on the mean surface: above the container centre, at the fill height (world space).</summary>
        public Vector3 SurfacePoint { get; private set; }

        /// <summary>Unit normal of the mean surface, pointing out of the liquid (world space).</summary>
        public Vector3 SurfaceNormal => SurfacePlane.normal;

        /// <inheritdoc />
        public float FillLevel01
        {
            get => _fillLevel01;
            set => _fillLevel01 = Mathf.Clamp01(value);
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

        /// <summary>Physical viscous damping ratio along the tank's X axis this frame (boundary layer + bulk).</summary>
        public float ViscousDampingRatioX { get; private set; }

        /// <summary>Physical viscous damping ratio along the tank's Z axis this frame (boundary layer + bulk).</summary>
        public float ViscousDampingRatioZ { get; private set; }

        /// <summary>Total damping ratio used along X this frame (viscous + residual + amplitude-dependent).</summary>
        public float DampingRatioX { get; private set; }

        /// <summary>Total damping ratio used along Z this frame (viscous + residual + amplitude-dependent).</summary>
        public float DampingRatioZ { get; private set; }

        /// <summary>Natural slosh frequency along the tank's X axis this frame (rad/s).</summary>
        public float NaturalFrequencyX { get; private set; }

        /// <summary>Natural slosh frequency along the tank's Z axis this frame (rad/s).</summary>
        public float NaturalFrequencyZ { get; private set; }

        /// <summary>Displayed surface slope along the tank's X axis (soft-clamped, dimensionless).</summary>
        public float SlopeX { get; private set; }

        /// <summary>Displayed surface slope along the tank's Z axis (soft-clamped, dimensionless).</summary>
        public float SlopeZ { get; private set; }

        /// <summary>Liquid depth used by the slosh model this frame (m): fill fraction of the vertical extent.</summary>
        public float FillDepth { get; private set; }

        /// <inheritdoc />
        public event Action<IWaterSurface> SurfaceUpdated;

        /// <inheritdoc />
        public float SignedDepth(Vector3 worldPosition)
        {
            // GetDistanceToPoint is positive on the normal's side (above the liquid); depth is the opposite.
            return -SurfacePlane.GetDistanceToPoint(worldPosition);
        }

        /// <summary>
        /// Puts the liquid back at rest (level, no motion) and recomputes the surface from the tank's current pose.
        /// Called automatically when the tank's motion is reset (e.g. after a teleport).
        /// </summary>
        public void ResetSlosh()
        {
            _axisX = default;
            _axisZ = default;
            SlopeX = 0f;
            SlopeZ = 0f;
            if (_box != null)
            {
                UpdateSurface(0f);
            }
        }

        private void Awake()
        {
            _box = GetComponent<BoxTankVolume>();
            _motion = GetComponent<TankMotionState>();
            if (_box == null || _motion == null)
            {
                if (!_hasLoggedMissingReference)
                {
                    Debug.LogError("LiquidSlosh needs a BoxTankVolume and a TankMotionState on the same GameObject.",
                        this);
                    _hasLoggedMissingReference = true;
                }

                enabled = false;
                return;
            }

            // Valid from the first frame, before any Update has run.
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
            Transform tank = _box.transform;
            Vector3 center = tank.position;
            Quaternion rotation = tank.rotation;
            float verticalHalfExtent = VolumeMath.BoxVerticalHalfExtent(rotation, _box.HalfExtents);

            // P = container centre horizontally, at min + fill·(max − min) vertically.
            float height = VolumeMath.FillHeight(center.y, verticalHalfExtent, _fillLevel01);
            Vector3 point = new Vector3(center.x, height, center.z);
            FillDepth = _fillLevel01 * 2f * verticalHalfExtent;

            // Tank X and Z projected onto the horizontal plane: the two directions the surface can tilt along.
            HorizontalAxes(rotation, out Vector3 axisX, out Vector3 axisZ);

            // First-mode natural frequency per axis, ω² = (πg/L)·tanh(πh/L), with L the tank's inner length along it.
            Vector3 innerSize = _box.InnerSize;
            NaturalFrequencyX = SloshMath.RectangularFrequency(innerSize.x, FillDepth);
            NaturalFrequencyZ = SloshMath.RectangularFrequency(innerSize.z, FillDepth);

            // Physical viscous damping per axis: wall/bottom boundary layer (Keulegan) plus bulk dissipation 2νk²/ω.
            // Sloshing along X runs along the tank's length (breadth = Z size), and vice versa.
            float viscosity = KinematicViscosity;
            ViscousDampingRatioX =
                SloshMath.RectangularViscousDamping(viscosity, innerSize.x, innerSize.z, FillDepth, NaturalFrequencyX) +
                SloshMath.BulkViscousDamping(viscosity, Mathf.PI / innerSize.x, NaturalFrequencyX);
            ViscousDampingRatioZ =
                SloshMath.RectangularViscousDamping(viscosity, innerSize.z, innerSize.x, FillDepth, NaturalFrequencyZ) +
                SloshMath.BulkViscousDamping(viscosity, Mathf.PI / innerSize.z, NaturalFrequencyZ);

            if (deltaTime > 0f)
            {
                Advance(deltaTime, rotation, axisX, axisZ);
            }

            // Soft clamp: s_max·tanh(s/s_max), so the displayed surface never tilts past _maxSlopeDegrees.
            float maxSlope = Mathf.Tan(_maxSlopeDegrees * Mathf.Deg2Rad);
            float slopeX = SloshMath.SoftClampSlope(_axisX.Slope, maxSlope);
            float slopeZ = SloshMath.SoftClampSlope(_axisZ.Slope, maxSlope);

            // Keep the surface inside the container: the highest corner may rise only as far as the smaller of the
            // gaps from the fill level to the top and to the floor. Otherwise the top of the tank would cut the
            // surface off and liquid would seem to vanish on the high side.
            float headroom = Mathf.Min(center.y + verticalHalfExtent - height, height - (center.y - verticalHalfExtent));
            SloshMath.ClampSlopesToHeadroom(ref slopeX, ref slopeZ, 0.5f * innerSize.x, 0.5f * innerSize.z, headroom);

            // A positive slope rises towards +axis, so the normal leans the other way: n ∝ up − s_x·x̂_h − s_z·ẑ_h.
            Vector3 normal = (Vector3.up - slopeX * axisX - slopeZ * axisZ).normalized;

            if (!MotionMath.IsFinite(point) || !MotionMath.IsFinite(normal) || !_axisX.IsFinite || !_axisZ.IsFinite)
            {
                if (!_hasLoggedNonFinite)
                {
                    Debug.LogWarning("LiquidSlosh produced a non-finite surface; the slosh was reset.", this);
                    _hasLoggedNonFinite = true;
                }

                // Rest state: level surface. The last valid point is kept if even the pose is invalid.
                _axisX = default;
                _axisZ = default;
                slopeX = 0f;
                slopeZ = 0f;
                normal = Vector3.up;
                if (!MotionMath.IsFinite(point))
                {
                    point = SurfacePoint;
                }
            }

            SlopeX = slopeX;
            SlopeZ = slopeZ;
            SurfacePoint = point;
            SurfacePlane = new Plane(normal, point);
        }

        /// <summary>Integrates both slosh axes over one frame from the tank's measured motion.</summary>
        private void Advance(float deltaTime, Quaternion rotation, Vector3 axisX, Vector3 axisZ)
        {
            // Driving acceleration along each horizontal axis (m/s²), from the measured liquid-centre motion.
            Vector3 acceleration = _motion.LinearAcceleration;
            float drivingX = Vector3.Dot(acceleration, axisX);
            float drivingZ = Vector3.Dot(acceleration, axisZ);

            // Heuristic rotation coupling, in the tank's own frame. A point at height d above the centre of a body
            // rotating about local Z with angular acceleration α_z accelerates by −d·α_z along local X (Unity's
            // left-handed rotation takes +Y towards −X); about local X it accelerates by +d·α_x along local Z.
            // Rotation about the vertical axis does not drive slosh.
            Vector3 localAngularAcceleration = Quaternion.Inverse(rotation) * _motion.AngularAcceleration;
            drivingX -= SloshMath.RotationCouplingAcceleration(_rotationCoupling, FillDepth, localAngularAcceleration.z);
            drivingZ += SloshMath.RotationCouplingAcceleration(_rotationCoupling, FillDepth, localAngularAcceleration.x);

            // Total damping per axis: physical viscous + residual (game feel) + amplitude-dependent (run-up and
            // breaking grow with wave height). The amplitude is the oscillation's envelope, so damping does not
            // flicker as the slope swings through zero. It is held constant over this frame's sub-steps.
            DampingRatioX = TotalDamping(ViscousDampingRatioX, SloshMath.SlopeAmplitude(_axisX, NaturalFrequencyX));
            DampingRatioZ = TotalDamping(ViscousDampingRatioZ, SloshMath.SlopeAmplitude(_axisZ, NaturalFrequencyZ));

            SloshMath.Step(ref _axisX, NaturalFrequencyX, DampingRatioX, drivingX, deltaTime);
            SloshMath.Step(ref _axisZ, NaturalFrequencyZ, DampingRatioZ, drivingZ, deltaTime);
        }

        private float TotalDamping(float viscousDampingRatio, float slopeAmplitude)
        {
            float total = viscousDampingRatio + _residualDampingRatio +
                          SloshMath.AmplitudeDamping(_amplitudeDamping, slopeAmplitude);
            return Mathf.Clamp(total, 0f, SloshMath.MaximumDampingRatio);
        }

        /// <summary>
        /// The tank's local X and Z axes projected onto the horizontal plane and normalized. If one of them is
        /// (nearly) vertical, it is rebuilt perpendicular to the other so the pair stays usable.
        /// </summary>
        private static void HorizontalAxes(Quaternion rotation, out Vector3 axisX, out Vector3 axisZ)
        {
            Vector3 x = Vector3.ProjectOnPlane(rotation * Vector3.right, Vector3.up);
            Vector3 z = Vector3.ProjectOnPlane(rotation * Vector3.forward, Vector3.up);
            const float minimumSquaredLength = 1e-6f;

            if (z.sqrMagnitude < minimumSquaredLength)
            {
                axisX = x.normalized;
                // Unity is left-handed: right × up = forward.
                axisZ = Vector3.Cross(axisX, Vector3.up);
                return;
            }

            axisZ = z.normalized;
            // up × forward = right.
            axisX = x.sqrMagnitude < minimumSquaredLength ? Vector3.Cross(Vector3.up, axisZ) : x.normalized;
        }

        private static float ClampViscosity(float value)
        {
            // Zero viscosity would mean zero damping (endless slosh); 1 m²/s is far beyond any pourable liquid and the
            // damping clamp has long saturated there.
            return Mathf.Clamp(value, 1e-8f, 1f);
        }

        private void OnValidate()
        {
            // Fill is a fraction of the container's height range.
            _fillLevel01 = Mathf.Clamp01(_fillLevel01);
            // See ClampViscosity.
            _kinematicViscosity = ClampViscosity(_kinematicViscosity);
            // A damping ratio is non-negative; past 2 more damping makes no visible difference.
            _residualDampingRatio = Mathf.Clamp(_residualDampingRatio, 0f, SloshMath.MaximumDampingRatio);
            // 0 is pure linear theory; beyond 50 even a small slosh would be killed in one swing.
            _amplitudeDamping = Mathf.Clamp(_amplitudeDamping, 0f, 50f);
            // 0 disables the heuristic; beyond 2 rotation would dominate translation unrealistically.
            _rotationCoupling = Mathf.Clamp(_rotationCoupling, 0f, 2f);
            // Below 1° the liquid could barely move; at 89° tan() explodes and the surface could stand vertical.
            _maxSlopeDegrees = Mathf.Clamp(_maxSlopeDegrees, 1f, 89f);
        }

        private void OnDrawGizmosSelected()
        {
            BoxTankVolume box = _box != null ? _box : GetComponent<BoxTankVolume>();
            if (box == null)
            {
                return;
            }

            Vector3 center = box.transform.position;
            float verticalHalfExtent = VolumeMath.BoxVerticalHalfExtent(box.transform.rotation, box.HalfExtents);
            Vector3 point = Application.isPlaying
                ? SurfacePoint
                : new Vector3(center.x, VolumeMath.FillHeight(center.y, verticalHalfExtent, _fillLevel01), center.z);
            Vector3 normal = Application.isPlaying ? SurfaceNormal : Vector3.up;

            // Cyan: the mean surface as a square sized to the tank's footprint, tilted with the slosh.
            float size = 2f * Mathf.Max(box.HalfExtents.x, box.HalfExtents.z);
            Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.8f);
            Gizmos.matrix = Matrix4x4.TRS(point, Quaternion.FromToRotation(Vector3.up, normal), Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(size, 0f, size));
            Gizmos.matrix = Matrix4x4.identity;

            // White: the fill point and the surface normal.
            Gizmos.color = Color.white;
            Gizmos.DrawWireSphere(point, 0.015f);
            Gizmos.DrawLine(point, point + 0.15f * normal);
        }
    }
}
