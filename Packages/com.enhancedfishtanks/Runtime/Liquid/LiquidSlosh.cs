using System;
using EnhancedFishtanks.Containers;
using EnhancedFishtanks.Tank;
using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// Owns the liquid's free surface for one tank: where it is (fill level) and how it moves as the tank moves
    /// (slosh). Publishes the mean surface as an <see cref="IWaterSurface"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every frame (execution order -100, after <see cref="TankMotionState"/> has measured the tank at -200):
    /// </para>
    /// <list type="number">
    /// <item>The rest surface is a level plane at the height that keeps the liquid's volume constant however the
    /// container is tilted. The volume is fixed by <see cref="FillLevel01"/> as the fill height of the upright
    /// container; when the container's orientation, fill or shape changes, the plane's height is solved again from
    /// that volume (exact box and lathe volume formulas, see <see cref="FillMath"/>).</item>
    /// <item>The surface is a sum of linear sloshing modes along each of the container's two horizontal axes:
    /// η = Σ βₘ·ψₘ(x) + Σ βₙ·ψₙ(z). A box tank uses its odd rectangular modes m = 1, 3, 5, 7; a lathed container
    /// (cup, bottle) uses the first four antisymmetric cylinder modes J₁(ξₙr/R)·cosθ (and ·sinθ), with R the radius
    /// of its free surface (narrower in a bottle's shoulder). All modes live in the free surface's own frame: two
    /// horizontal axes through the point where the container axis crosses the surface, sized to the surface's
    /// actual width, which grows when the container tilts. These are the only modes horizontal shaking excites (see <see cref="SloshMath"/>). Each mode is a damped oscillator with its own natural frequency from the
    /// dispersion relation ω² = g_eff·k·tanh(kh), driven by the tank's exact per-frame change in velocity. The
    /// effective gravity includes the tank's vertical acceleration, so lifting the tank stiffens the slosh and
    /// dropping it softens it.</item>
    /// <item>Vertical motion also moves the surface directly (a phenomenological vertical response, see
    /// <see cref="SloshMath.VerticalResponseForcing"/>): the edges climb when the container is lifted and drop when
    /// it is lowered, then ring. Pulled down faster than gravity, the liquid lifts off the floor and floats as a
    /// layer between two level planes (volume kept exact); when it lands, the impact splashes into the symmetric
    /// modes (see <see cref="SloshMath.StepLiftOff"/>).</item>
    /// <item>Damping per mode is the physical viscous damping (Keulegan's boundary-layer formula plus bulk
    /// dissipation, from the liquid's viscosity and the tank's size), a small residual game-feel term, and a term
    /// growing with slosh amplitude that stands for run-up and wave breaking. Big sloshes die within a swing or
    /// two, short waves die faster than long ones, and small sway lingers briefly, as in real tanks.</item>
    /// <item>The displayed amplitudes are soft-limited so the surface never tilts past a maximum angle and never
    /// rises past the top of the container (or sinks below its floor), which keeps the surface whole and
    /// volume-neutral (every mode integrates to zero over the tank).</item>
    /// </list>
    /// <para>
    /// <see cref="SurfacePlane"/> is the least-squares mean plane of that surface; cosmetic ripples drawn by the
    /// shader are not included. The full wavy surface can be sampled with <see cref="SurfaceHeightOffset"/>. Every
    /// tank owns its own state, so shaking one tank never affects another.
    /// </para>
    /// </remarks>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TankMotionState))]
    public sealed class LiquidSlosh : MonoBehaviour, IWaterSurface
    {
        private const int ModeCount = SloshMath.ModesPerAxis;
        private const int EvenModeCount = SloshMath.EvenModesPerAxis;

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

        [Tooltip("Tiny share of vertical acceleration leaked into every mode, as real tanks' meniscus and " +
                 "imperfections do; it seeds the waves that vertical shaking then amplifies (Faraday waves).")]
        [SerializeField]
        private float _verticalImperfection = 1e-3f;

        [Tooltip("How strongly the surface reacts to lifting and lowering: the edges climb when the container is " +
                 "lifted and drop when it is lowered (fraction of the half width per g). 0 = ideal-fluid theory.")]
        [SerializeField]
        private float _verticalResponse = 0.1f;

        [Tooltip("Let the liquid float up off the floor when the container is pulled down faster than gravity, " +
                 "and splash when it lands.")]
        [SerializeField]
        private bool _liftOff = true;

        [Tooltip("How hard a landing splashes: speed given to the centre per m/s of impact.")]
        [SerializeField]
        private float _landingSplash = 0.3f;

        [Tooltip("Heuristic strength of slosh driven by the tank's angular acceleration (0 disables it).")]
        [SerializeField]
        private float _rotationCoupling = 0.5f;

        [Tooltip("Largest surface tilt, in degrees; slopes approach it smoothly and never exceed it. The surface is " +
                 "also limited so it never leaves the container.")]
        [SerializeField]
        private float _maxSlopeDegrees = 20f;

        // The container: exactly one of _box / _lathe is set (both are the same object as _volume).
        private ITankVolume _volume;
        private BoxTankVolume _box;
        private LatheTankVolume _lathe;
        private TankMotionState _motion;
        private bool _hasLoggedMissingReference;
        private bool _hasLoggedNonFinite;

        // Mode state and this frame's per-mode constants, along the tank's (horizontally projected) X and Z axes.
        // Fixed-size arrays allocated once with the component; nothing is allocated per frame.
        private readonly SloshModeState[] _modesX = new SloshModeState[ModeCount];
        private readonly SloshModeState[] _modesZ = new SloshModeState[ModeCount];
        private readonly float[] _frequencyX = new float[ModeCount];
        private readonly float[] _frequencyZ = new float[ModeCount];
        private readonly float[] _viscousDampingX = new float[ModeCount];
        private readonly float[] _viscousDampingZ = new float[ModeCount];
        private readonly float[] _forcingX = new float[ModeCount];
        private readonly float[] _forcingZ = new float[ModeCount];

        // Symmetric modes, driven only parametrically by vertical shaking. Box: m = 2, 4 along each axis. Lathe: the
        // two axisymmetric modes, stored in the X arrays (the Z arrays stay at rest).
        private readonly SloshModeState[] _evenModesX = new SloshModeState[EvenModeCount];
        private readonly SloshModeState[] _evenModesZ = new SloshModeState[EvenModeCount];
        private readonly float[] _evenFrequencyX = new float[EvenModeCount];
        private readonly float[] _evenFrequencyZ = new float[EvenModeCount];
        private readonly float[] _evenViscousDampingX = new float[EvenModeCount];
        private readonly float[] _evenViscousDampingZ = new float[EvenModeCount];

        // Volume-preserving rest level (local u·p ≤ level, u = world up in the container frame), recomputed only when
        // the container's orientation, fill or shape changes.
        private readonly float[] _latheRadii = new float[LatheProfile.SampleCount];
        private bool _hasLevelCache;
        private Quaternion _cachedLevelRotation;
        private float _cachedLevelFill;
        private Vector3 _cachedLevelShape;
        private double _level;
        private double _levelMin;
        private double _levelMax;
        private double _targetVolume;

        // Exact volume left by the last AddLiquid/RemoveLiquid, valid while the fill is still the one it set: small
        // additions to a big tank would otherwise be lost to the rounding of the float fill level.
        private double _heldVolume;
        private float _heldFill = -1f;
        private Vector3 _upLocal = Vector3.up;

        // Largest air gap under floating liquid (its top at the highest point), for the current pose.
        private double _maxGap;
        private LiftOffState _lift;

        // Where the liquid is this frame: its underside (the lowest point unless it floats) and its rest surface.
        private double _bottomLevel;
        private double _surfaceLevel;

        // The free surface's own frame this frame (see UpdateSurfaceFrame): horizontal slosh axes, half-widths along
        // them, the chords' centre, where the container axis crosses the surface, and a lathe's surface radius.
        private Vector3 _surfaceAxisX = Vector3.right;
        private Vector3 _surfaceAxisZ = Vector3.forward;
        private float _surfaceHalfX = 0.5f;
        private float _surfaceHalfZ = 0.5f;
        private Vector3 _surfaceCentre;
        private Vector3 _surfaceAxisPoint;
        private float _surfaceRadius;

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

        /// <summary>
        /// Gravity felt by the liquid this frame (m/s²): g plus the tank's unfiltered upward acceleration, clamped.
        /// </summary>
        public float EffectiveGravity { get; private set; } = SloshMath.Gravity;

        /// <summary>Natural frequency of the first mode along the tank's X axis this frame (rad/s).</summary>
        public float NaturalFrequencyX => _frequencyX[0];

        /// <summary>Natural frequency of the first mode along the tank's Z axis this frame (rad/s).</summary>
        public float NaturalFrequencyZ => _frequencyZ[0];

        /// <summary>Physical viscous damping ratio of the first X mode this frame (boundary layer + bulk).</summary>
        public float ViscousDampingRatioX => _viscousDampingX[0];

        /// <summary>Physical viscous damping ratio of the first Z mode this frame (boundary layer + bulk).</summary>
        public float ViscousDampingRatioZ => _viscousDampingZ[0];

        /// <summary>Total damping ratio of the first X mode this frame (viscous + residual + amplitude-dependent).</summary>
        public float DampingRatioX { get; private set; }

        /// <summary>Total damping ratio of the first Z mode this frame (viscous + residual + amplitude-dependent).</summary>
        public float DampingRatioZ { get; private set; }

        /// <summary>
        /// Displayed amplitudes (m) of the four X modes (box: m = 1, 3, 5, 7; lathe: cylinder modes n = 1..4), after
        /// the soft limits. Read by the renderer.
        /// </summary>
        public Vector4 ModeAmplitudesX { get; private set; }

        /// <summary>Displayed amplitudes (m) of the four Z modes, after the soft limits.</summary>
        public Vector4 ModeAmplitudesZ { get; private set; }

        /// <summary>
        /// Displayed amplitudes (m) of the symmetric modes, after the soft limits: box (X m = 2, X m = 4, Z m = 2,
        /// Z m = 4); lathe (axisymmetric mode 1, axisymmetric mode 2, 0, 0). Only vertical shaking excites them.
        /// </summary>
        public Vector4 EvenModeAmplitudes { get; private set; }

        /// <summary>Mean (best-fit) surface slope along the tank's X axis (dimensionless).</summary>
        public float SlopeX { get; private set; }

        /// <summary>Mean (best-fit) surface slope along the tank's Z axis (dimensionless).</summary>
        public float SlopeZ { get; private set; }

        /// <summary>
        /// Upper bound on how far the displayed surface rises above (or sinks below) the rest level anywhere in
        /// the container (m): Σ|βₘ|·max|ψₘ| + Σ|βₙ|·max|ψₙ|. Kept below the headroom to the top and floor.
        /// </summary>
        public float PeakSurfaceRise { get; private set; }

        /// <summary>
        /// Room the surface has this frame (m): the smaller of the gap up to the container's highest point and down to
        /// the liquid's underside, measured from the rest level.
        /// </summary>
        public float Headroom { get; private set; }

        /// <summary>
        /// Volume of liquid in the container (m³): the inner volume below the fill height of the upright container.
        /// Kept constant when the container tilts; changed only by <see cref="AddLiquid"/> and
        /// <see cref="RemoveLiquid"/> (pouring) or by setting <see cref="FillLevel01"/>.
        /// </summary>
        public float LiquidVolume { get; private set; }

        /// <summary>Inner volume of the container (m³): what it holds when full.</summary>
        public float MaximumVolume
        {
            get
            {
                if (_lathe != null)
                {
                    _lathe.CopyRadii(_latheRadii);
                    float height = _lathe.Height;
                    return (float)FillMath.LatheVolumeBelow(_latheRadii, height, Vector3.up, height);
                }

                Vector3 size = _box != null ? _box.InnerSize : Vector3.zero;
                return size.x * size.y * size.z;
            }
        }

        /// <summary>
        /// Pours <paramref name="volume"/> (m³) of liquid in (e.g. from another container's stream), up to full.
        /// Returns the volume actually taken; the rest would overflow. The surface rises at the next update.
        /// </summary>
        public float AddLiquid(float volume)
        {
            if (!(volume > 0f))
            {
                return 0f;
            }

            double current = CurrentVolume();
            float taken = (float)Math.Min(volume, Math.Max(MaximumVolume - current, 0.0));
            SetUprightVolume(current + taken);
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

            double current = CurrentVolume();
            float removed = (float)Math.Min(volume, current);
            SetUprightVolume(current - removed);
            return removed;
        }

        /// <summary>
        /// Volume (m³) of the liquid as placed this frame, recomputed from the solved levels: the container's volume
        /// between the liquid's underside and its rest surface. Equals <see cref="LiquidVolume"/> up to the solver's
        /// precision, also while the liquid floats (a check for tests and tools; not per-frame).
        /// </summary>
        public double PlacedLiquidVolume()
        {
            return _volume == null ? 0.0 : VolumeBelow(_surfaceLevel) - VolumeBelow(_bottomLevel);
        }

        /// <summary>
        /// Height (m) of the air gap under the liquid: 0 while it rests on the floor, positive while it floats after
        /// the container was pulled down faster than gravity.
        /// </summary>
        public float LiftGap => _lift.Gap;

        /// <summary>
        /// A point on the liquid's underside (world space): a level plane, at the container's lowest point unless the
        /// liquid floats (<see cref="LiftGap"/> &gt; 0).
        /// </summary>
        public Vector3 BottomPoint { get; private set; }

        /// <summary>
        /// The free surface's frame, packed for the shaders: (x, z of the horizontal slosh axis X, half-width of the
        /// surface along X, half-width along Z) in metres. Axis Z is axis X turned 90° about world up.
        /// </summary>
        public Vector4 SurfaceFrame => new Vector4(_surfaceAxisX.x, _surfaceAxisX.z, _surfaceHalfX, _surfaceHalfZ);

        /// <summary>
        /// The free surface's centre, packed for the shaders: (world x, world z, a lathed container's surface radius,
        /// 0). Mode shapes are measured from this point.
        /// </summary>
        public Vector4 SurfaceCentre => new Vector4(_surfaceCentre.x, _surfaceCentre.z, _surfaceRadius, 0f);

        /// <summary>
        /// Strength of the vertical response (0 = ideal-fluid theory, where only Faraday resonance reacts to vertical
        /// motion). See <see cref="SloshMath.VerticalResponseForcing"/>.
        /// </summary>
        public float VerticalResponse
        {
            get => _verticalResponse;
            set => _verticalResponse = ClampVerticalResponse(value);
        }

        /// <summary>Whether the liquid may lift off the floor and splash when it lands.</summary>
        public bool LiftOffEnabled
        {
            get => _liftOff;
            set => _liftOff = value;
        }

        /// <summary>Liquid depth used by the slosh model this frame (m): from the liquid's underside to its rest surface.</summary>
        public float FillDepth { get; private set; }

        /// <inheritdoc />
        public event Action<IWaterSurface> SurfaceUpdated;

        /// <summary>
        /// Raised when liquid that had lifted off the floor lands again, with the impact speed (m/s, relative to the
        /// container). Cosmetic effects (foam, spray) use it for a splash burst.
        /// </summary>
        public event Action<LiquidSlosh, float> Landed;

        /// <summary>
        /// Raised after <see cref="ResetSlosh"/> (also on the tank's motion reset): the surface jumped to rest, so
        /// effects that track it over time should start afresh.
        /// </summary>
        public event Action<LiquidSlosh> SloshReset;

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
            if (_volume == null)
            {
                return 0f;
            }

            // Coordinates along the surface's horizontal slosh axes, measured from its centre.
            Vector3 offset = worldPosition - _surfaceCentre;
            float s = Vector3.Dot(offset, _surfaceAxisX);
            float t = Vector3.Dot(offset, _surfaceAxisZ);
            Vector4 ax = ModeAmplitudesX;
            Vector4 az = ModeAmplitudesZ;
            float height = 0f;
            if (_lathe != null)
            {
                // Cylinder modes on a circle of the surface radius; a tilted lathe's level ellipse is mapped onto it.
                float radius = Mathf.Max(_surfaceRadius, LatheMath.MinimumRadius);
                float x = s * radius / _surfaceHalfX;
                float z = t * radius / _surfaceHalfZ;
                for (int i = 0; i < ModeCount; i++)
                {
                    height += ax[i] * SloshMath.CylinderModeShape(radius, i, x, z) +
                              az[i] * SloshMath.CylinderModeShape(radius, i, z, x);
                }

                float r = Mathf.Sqrt(x * x + z * z);
                Vector4 axisymmetric = EvenModeAmplitudes;
                for (int i = 0; i < EvenModeCount; i++)
                {
                    height += axisymmetric[i] * SloshMath.CylinderAxisymmetricShape(radius, i, r);
                }

                return height;
            }

            float lengthX = 2f * _surfaceHalfX;
            float lengthZ = 2f * _surfaceHalfZ;
            for (int i = 0; i < ModeCount; i++)
            {
                int m = SloshMath.ModeNumber(i);
                height += ax[i] * SloshMath.ModeShape(lengthX, m, s) + az[i] * SloshMath.ModeShape(lengthZ, m, t);
            }

            Vector4 even = EvenModeAmplitudes;
            for (int i = 0; i < EvenModeCount; i++)
            {
                int m = SloshMath.EvenModeNumber(i);
                height += even[i] * SloshMath.ModeShape(lengthX, m, s) + even[i + 2] * SloshMath.ModeShape(lengthZ, m, t);
            }

            return height;
        }

        /// <summary>
        /// Puts the liquid back at rest (level, no motion) and recomputes the surface from the tank's current pose.
        /// Called automatically when the tank's motion is reset (e.g. after a teleport).
        /// </summary>
        public void ResetSlosh()
        {
            Array.Clear(_modesX, 0, ModeCount);
            Array.Clear(_modesZ, 0, ModeCount);
            Array.Clear(_evenModesX, 0, EvenModeCount);
            Array.Clear(_evenModesZ, 0, EvenModeCount);
            _lift = default;
            if (_volume != null)
            {
                UpdateSurface(0f);
            }

            SloshReset?.Invoke(this);
        }

        private void Awake()
        {
            _volume = GetComponent<ITankVolume>();
            _box = _volume as BoxTankVolume;
            _lathe = _volume as LatheTankVolume;
            _motion = GetComponent<TankMotionState>();
            if ((_box == null && _lathe == null) || _motion == null)
            {
                if (!_hasLoggedMissingReference)
                {
                    Debug.LogError("LiquidSlosh needs a BoxTankVolume or LatheTankVolume and a TankMotionState on the " +
                                   "same GameObject.", this);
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
            Transform container = ContainerTransform;
            Quaternion rotation = container.rotation;

            // Rest surface: the level that keeps the liquid's volume (solved only when the pose or fill changed),
            // raised with the liquid while it floats off the floor. P = container centre horizontally, at that
            // level; world height = container origin + level.
            UpdateRestLevel(rotation);
            if (deltaTime > 0f && _motion != null)
            {
                AdvanceLiftOff(deltaTime);
            }

            PlaceLiquid();
            FillDepth = (float)(_surfaceLevel - _bottomLevel);

            // Tank X projected onto the horizontal plane, and the horizontal direction at right angles to it: the two
            // directions the surface sloshes along. Then the surface's own frame and size along them.
            HorizontalAxes(rotation, out Vector3 axisX, out Vector3 axisZ);
            UpdateSurfaceFrame(container, axisX, axisZ);
            Vector3 point = new Vector3(_surfaceAxisPoint.x, container.position.y + (float)_surfaceLevel,
                _surfaceAxisPoint.z);
            Vector3 bottomPoint = new Vector3(point.x, container.position.y + (float)_bottomLevel, point.z);

            // Gravity felt by the liquid: g plus the tank's unfiltered upward acceleration. Unfiltered so that
            // vertical vibration of several hertz keeps its full strength: it modulates every mode's restoring force
            // (a damped Mathieu equation) and drives Faraday waves near twice a mode's frequency.
            EffectiveGravity = _motion != null
                ? SloshMath.EffectiveGravity(Vector3.Dot(_motion.RawLinearAcceleration, Vector3.up))
                : SloshMath.Gravity;

            // Mode sizes from the actual free surface: a box's chords, or a lathe's radius at the surface height.
            float lengthX = SurfaceLength(true);
            float lengthZ = SurfaceLength(false);
            if (_lathe != null)
            {
                float radius = 0.5f * lengthX;
                UpdateCylinderModeConstants(radius, _frequencyX, _viscousDampingX, _forcingX);
                UpdateCylinderModeConstants(radius, _frequencyZ, _viscousDampingZ, _forcingZ);
                UpdateAxisymmetricModeConstants(radius, _evenFrequencyX, _evenViscousDampingX);
                UpdateAxisymmetricModeConstants(radius, _evenFrequencyZ, _evenViscousDampingZ);
            }
            else
            {
                UpdateModeConstants(lengthX, lengthZ, _frequencyX, _viscousDampingX, _forcingX);
                UpdateModeConstants(lengthZ, lengthX, _frequencyZ, _viscousDampingZ, _forcingZ);
                UpdateEvenModeConstants(lengthX, lengthZ, _evenFrequencyX, _evenViscousDampingX);
                UpdateEvenModeConstants(lengthZ, lengthX, _evenFrequencyZ, _evenViscousDampingZ);
            }

            if (deltaTime > 0f)
            {
                Advance(deltaTime, rotation, axisX, axisZ, lengthX, lengthZ);
            }

            // Soft limits on the displayed surface (the simulated state is left untouched):
            // - steepness: the slope bound Σ|βₘ|·max|ψₘ|·kₘ over both axes stays below tan(_maxSlopeDegrees);
            // - headroom: the rise bound Σ|βₘ|·max|ψₘ| stays below the gap from the fill level to the top and to
            //   the floor, so the container never cuts the surface off.
            float riseX = 0f;
            float riseZ = 0f;
            float steepness = 0f;
            for (int i = 0; i < ModeCount; i++)
            {
                float shapeMaximum = ShapeMaximum(i);
                riseX += Mathf.Abs(_modesX[i].Amplitude) * shapeMaximum;
                riseZ += Mathf.Abs(_modesZ[i].Amplitude) * shapeMaximum;
                steepness += shapeMaximum * (Mathf.Abs(_modesX[i].Amplitude) * Wavenumber(lengthX, i) +
                                             Mathf.Abs(_modesZ[i].Amplitude) * Wavenumber(lengthZ, i));
            }

            for (int i = 0; i < EvenModeCount; i++)
            {
                float shapeMaximum = EvenShapeMaximum(i);
                riseX += Mathf.Abs(_evenModesX[i].Amplitude) * shapeMaximum;
                riseZ += Mathf.Abs(_evenModesZ[i].Amplitude) * shapeMaximum;
                steepness += shapeMaximum * (Mathf.Abs(_evenModesX[i].Amplitude) * EvenWavenumber(lengthX, i) +
                                             Mathf.Abs(_evenModesZ[i].Amplitude) * EvenWavenumber(lengthZ, i));
            }

            float headroom = (float)Math.Min(_levelMax - _surfaceLevel, _surfaceLevel - _bottomLevel);
            Headroom = headroom;
            float scale = Mathf.Min(
                SloshMath.SoftLimitScale(riseX + riseZ, Mathf.Max(headroom, 1e-4f)),
                SloshMath.SoftLimitScale(steepness, Mathf.Tan(_maxSlopeDegrees * Mathf.Deg2Rad)));

            Vector4 amplitudesX = Vector4.zero;
            Vector4 amplitudesZ = Vector4.zero;
            float slopeX = 0f;
            float slopeZ = 0f;
            for (int i = 0; i < ModeCount; i++)
            {
                amplitudesX[i] = scale * _modesX[i].Amplitude;
                amplitudesZ[i] = scale * _modesZ[i].Amplitude;
                // Least-squares mean slope of the modal surface along each axis.
                slopeX += amplitudesX[i] * MeanSlopeFactor(lengthX, i);
                slopeZ += amplitudesZ[i] * MeanSlopeFactor(lengthZ, i);
            }

            // Symmetric modes add nothing to the mean slope.
            Vector4 evenAmplitudes = scale * new Vector4(_evenModesX[0].Amplitude, _evenModesX[1].Amplitude,
                _evenModesZ[0].Amplitude, _evenModesZ[1].Amplitude);

            // A positive slope rises towards +axis, so the normal leans the other way: n ∝ up − s_x·x̂_h − s_z·ẑ_h.
            Vector3 normal = (Vector3.up - slopeX * axisX - slopeZ * axisZ).normalized;

            if (!MotionMath.IsFinite(point) || !MotionMath.IsFinite(normal) || !MotionMath.IsFinite(amplitudesX) ||
                !MotionMath.IsFinite(amplitudesZ) || !MotionMath.IsFinite(evenAmplitudes))
            {
                if (!_hasLoggedNonFinite)
                {
                    Debug.LogWarning("LiquidSlosh produced a non-finite surface; the slosh was reset.", this);
                    _hasLoggedNonFinite = true;
                }

                // Rest state: level surface. The last valid point is kept if even the pose is invalid.
                Array.Clear(_modesX, 0, ModeCount);
                Array.Clear(_modesZ, 0, ModeCount);
                Array.Clear(_evenModesX, 0, EvenModeCount);
                Array.Clear(_evenModesZ, 0, EvenModeCount);
                _lift = default;
                amplitudesX = Vector4.zero;
                amplitudesZ = Vector4.zero;
                evenAmplitudes = Vector4.zero;
                slopeX = 0f;
                slopeZ = 0f;
                riseX = 0f;
                riseZ = 0f;
                scale = 1f;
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
            EvenModeAmplitudes = evenAmplitudes;
            PeakSurfaceRise = scale * (riseX + riseZ);
            SlopeX = slopeX;
            SlopeZ = slopeZ;
            SurfacePoint = point;
            BottomPoint = bottomPoint;
            SurfacePlane = new Plane(normal, SurfacePoint);
        }

        /// <summary>
        /// Natural frequency, physical viscous damping and forcing coefficient of every mode along one axis, for
        /// this frame's depth and effective gravity.
        /// </summary>
        /// <param name="length">Tank length along the axis (m).</param>
        /// <param name="breadth">Tank breadth across the axis (m).</param>
        private void UpdateModeConstants(float length, float breadth, float[] frequency, float[] viscousDamping,
            float[] forcing)
        {
            float viscosity = KinematicViscosity;
            for (int i = 0; i < ModeCount; i++)
            {
                int m = SloshMath.ModeNumber(i);
                float k = SloshMath.ModeWavenumber(length, m);
                // ω² = g_eff·k·tanh(kh): the finite-depth dispersion relation.
                frequency[i] = SloshMath.ModeFrequency(EffectiveGravity, k, FillDepth);
                // Wall/bottom boundary layer (Keulegan) plus bulk dissipation 2νk²/ω.
                viscousDamping[i] =
                    SloshMath.RectangularViscousDamping(viscosity, length, breadth, FillDepth, frequency[i], m) +
                    SloshMath.BulkViscousDamping(viscosity, k, frequency[i]);
                forcing[i] = SloshMath.ModeForcingCoefficient(length, m, FillDepth);
            }
        }

        /// <summary>
        /// Natural frequency, physical viscous damping and forcing coefficient of the four cylinder modes along one
        /// axis (both axes are identical for a lathed container).
        /// </summary>
        /// <remarks>
        /// Viscous damping uses the Stephens correlation for the first mode for every mode (APPROXIMATION: no
        /// published correlation for higher cylinder modes was used), plus the bulk term 2νk²/ω, which grows with k
        /// and so damps the shorter modes harder.
        /// </remarks>
        private void UpdateCylinderModeConstants(float radius, float[] frequency, float[] viscousDamping,
            float[] forcing)
        {
            float viscosity = KinematicViscosity;
            float wallDamping = SloshMath.CylindricalViscousDamping(viscosity, radius, FillDepth);
            for (int i = 0; i < ModeCount; i++)
            {
                float k = SloshMath.CylinderModeWavenumber(radius, i);
                // ω² = g_eff·k·tanh(kh), k = ξₙ/R.
                frequency[i] = SloshMath.ModeFrequency(EffectiveGravity, k, FillDepth);
                viscousDamping[i] = wallDamping + SloshMath.BulkViscousDamping(viscosity, k, frequency[i]);
                forcing[i] = SloshMath.CylinderModeForcingCoefficient(radius, i, FillDepth);
            }
        }

        /// <summary>
        /// Natural frequency and physical viscous damping of the even box modes m = 2, 4 along one axis. They have no
        /// horizontal forcing (Qₘ = 0 for even m).
        /// </summary>
        private void UpdateEvenModeConstants(float length, float breadth, float[] frequency, float[] viscousDamping)
        {
            float viscosity = KinematicViscosity;
            for (int i = 0; i < EvenModeCount; i++)
            {
                int m = SloshMath.EvenModeNumber(i);
                float k = SloshMath.ModeWavenumber(length, m);
                frequency[i] = SloshMath.ModeFrequency(EffectiveGravity, k, FillDepth);
                viscousDamping[i] =
                    SloshMath.RectangularViscousDamping(viscosity, length, breadth, FillDepth, frequency[i], m) +
                    SloshMath.BulkViscousDamping(viscosity, k, frequency[i]);
            }
        }

        /// <summary>
        /// Natural frequency and physical viscous damping of the two axisymmetric cylinder modes, k = λₙ/R. Wall
        /// damping reuses the first-mode Stephens correlation (approximation, as for the higher antisymmetric modes).
        /// </summary>
        private void UpdateAxisymmetricModeConstants(float radius, float[] frequency, float[] viscousDamping)
        {
            float viscosity = KinematicViscosity;
            float wallDamping = SloshMath.CylindricalViscousDamping(viscosity, radius, FillDepth);
            for (int i = 0; i < EvenModeCount; i++)
            {
                float k = SloshMath.CylinderAxisymmetricRoot(i) / Mathf.Max(radius, 1e-4f);
                frequency[i] = SloshMath.ModeFrequency(EffectiveGravity, k, FillDepth);
                viscousDamping[i] = wallDamping + SloshMath.BulkViscousDamping(viscosity, k, frequency[i]);
            }
        }

        /// <summary>Largest |ψ| of symmetric mode i (1 for box modes; 2.48 and 3.33 for the axisymmetric modes).</summary>
        private float EvenShapeMaximum(int index)
        {
            return _lathe != null ? SloshMath.CylinderAxisymmetricShapeMaximum(index) : 1f;
        }

        /// <summary>Wavenumber of symmetric mode i along an axis of the given length.</summary>
        private float EvenWavenumber(float axisLength, int index)
        {
            return _lathe != null
                ? SloshMath.CylinderAxisymmetricRoot(index) / Mathf.Max(0.5f * axisLength, 1e-4f)
                : SloshMath.ModeWavenumber(axisLength, SloshMath.EvenModeNumber(index));
        }

        /// <summary>
        /// Solves the volume-preserving rest level for the container's current orientation, fill and shape, if any
        /// of them changed since the last solve (a tilt of more than 0.01° counts as a change).
        /// </summary>
        private void UpdateRestLevel(Quaternion rotation)
        {
            Vector3 shape = _lathe != null ? new Vector3(_lathe.Height, _lathe.MaxRadius, 0f) : _box.InnerSize;
            if (_hasLevelCache && _cachedLevelFill == _fillLevel01 && _cachedLevelShape == shape &&
                Quaternion.Angle(rotation, _cachedLevelRotation) < 0.01f)
            {
                return;
            }

            _upLocal = Quaternion.Inverse(rotation) * Vector3.up;
            double volume;
            if (_lathe != null)
            {
                _lathe.CopyRadii(_latheRadii);
                float height = _lathe.Height;
                // Liquid volume: everything below the fill height of the upright container (or the exact poured
                // volume that fill level was set from).
                volume = _heldFill == _fillLevel01
                    ? _heldVolume
                    : FillMath.LatheVolumeBelow(_latheRadii, height, Vector3.up, _fillLevel01 * height);
                FillMath.LatheLevelRange(_latheRadii, height, _upLocal, out _levelMin, out _levelMax);
            }
            else
            {
                Vector3 half = _box.HalfExtents;
                volume = _heldFill == _fillLevel01 ? _heldVolume : 8.0 * half.x * half.y * half.z * _fillLevel01;
                FillMath.BoxLevelRange(half, _upLocal, out _levelMin, out _levelMax);
            }

            _level = SolveLevel(volume);
            // The most the liquid can float up: until its top reaches the highest point, i.e. until the gap under
            // it holds all the air (the volume of the container minus the liquid).
            _maxGap = Math.Max(SolveLevel(VolumeBelow(_levelMax) - volume) - _levelMin, 0.0);
            _targetVolume = volume;
            LiquidVolume = (float)volume;
            _hasLevelCache = true;
            _cachedLevelRotation = rotation;
            _cachedLevelFill = _fillLevel01;
            _cachedLevelShape = shape;
        }

        /// <summary>The liquid's volume (m³): the held exact volume, or the volume the fill level stands for.</summary>
        private double CurrentVolume()
        {
            return _heldFill == _fillLevel01 ? _heldVolume : UprightVolume(_fillLevel01);
        }

        /// <summary>Volume (m³) of the upright container filled to <paramref name="fill"/> of its height.</summary>
        private float UprightVolume(float fill)
        {
            if (_lathe != null)
            {
                _lathe.CopyRadii(_latheRadii);
                float height = _lathe.Height;
                return (float)FillMath.LatheVolumeBelow(_latheRadii, height, Vector3.up, fill * height);
            }

            Vector3 size = _box != null ? _box.InnerSize : Vector3.zero;
            return size.x * size.y * size.z * fill;
        }

        /// <summary>
        /// Sets <see cref="FillLevel01"/> to the fill height that holds <paramref name="volume"/> (m³) upright, so the
        /// rest level is re-solved at the next update.
        /// </summary>
        private void SetUprightVolume(double volume)
        {
            float maximum = MaximumVolume;
            if (maximum <= 0f)
            {
                return;
            }

            volume = Math.Min(Math.Max(volume, 0.0), maximum);
            if (_lathe != null)
            {
                // CopyRadii ran in MaximumVolume; solve the upright level holding this volume.
                float height = _lathe.Height;
                double level = FillMath.SolveLatheLevel(_latheRadii, height, Vector3.up, volume);
                _fillLevel01 = Mathf.Clamp01((float)(level / height));
            }
            else
            {
                _fillLevel01 = Mathf.Clamp01((float)(volume / maximum));
            }

            _heldVolume = volume;
            _heldFill = _fillLevel01;
            // Re-solve the rest level even if the fill level did not change (an addition smaller than its rounding).
            _hasLevelCache = false;
        }

        /// <summary>Container volume (m³) on the side u·p ≤ level, for the current pose (see <see cref="FillMath"/>).</summary>
        private double VolumeBelow(double level)
        {
            return _lathe != null
                ? FillMath.LatheVolumeBelow(_latheRadii, _lathe.Height, _upLocal, level)
                : FillMath.BoxVolumeBelow(_box.HalfExtents, _upLocal, level);
        }

        /// <summary>The level with <paramref name="volume"/> (m³) of the container below it, for the current pose.</summary>
        private double SolveLevel(double volume)
        {
            return _lathe != null
                ? FillMath.SolveLatheLevel(_latheRadii, _lathe.Height, _upLocal, volume)
                : FillMath.SolveBoxLevel(_box.HalfExtents, _upLocal, volume);
        }

        /// <summary>
        /// Advances the lift-off state from the container's exact vertical acceleration; a landing splashes into the
        /// lowest symmetric mode (shared between the box's two axes).
        /// </summary>
        private void AdvanceLiftOff(float deltaTime)
        {
            if (!_liftOff)
            {
                _lift = default;
                return;
            }

            float upward = Vector3.Dot(_motion.LinearVelocityChange, Vector3.up) / deltaTime;
            float impactSpeed = SloshMath.StepLiftOff(ref _lift, upward, (float)_maxGap, deltaTime);
            if (impactSpeed > 0f)
            {
                Landed?.Invoke(this, impactSpeed);
                float rate = SloshMath.LandingSplashRate(_landingSplash, impactSpeed);
                if (_lathe != null)
                {
                    _evenModesX[0].Rate += rate;
                }
                else
                {
                    _evenModesX[0].Rate += 0.5f * rate;
                    _evenModesZ[0].Rate += 0.5f * rate;
                }
            }
        }

        /// <summary>
        /// Places the liquid between two level planes: its underside at the lowest point plus the lift-off gap, and
        /// its rest surface where the container volume between them equals the liquid volume. Resting on the floor
        /// that is just the cached rest level; floating, the surface is solved again each frame.
        /// </summary>
        private void PlaceLiquid()
        {
            if (_lift.Gap > 0f)
            {
                _bottomLevel = _levelMin + _lift.Gap;
                _surfaceLevel = SolveLevel(VolumeBelow(_bottomLevel) + _targetVolume);
            }
            else
            {
                _bottomLevel = _levelMin;
                _surfaceLevel = _level;
            }
        }

        /// <summary>The container's transform (box or lathe).</summary>
        private Transform ContainerTransform => _lathe != null ? _lathe.transform : _box.transform;

        /// <summary>
        /// World centre of the container's inner shape: the box centre, or half-way up a lathed container's axis.
        /// Used to place the edit-mode gizmo before the surface frame exists.
        /// </summary>
        private Vector3 ContainerCenter()
        {
            Transform container = ContainerTransform;
            return _lathe != null
                ? container.position + container.rotation * new Vector3(0f, 0.5f * _lathe.Height, 0f)
                : container.position;
        }

        /// <summary>
        /// Length of the free surface along its X (or Z) slosh axis: a box's chord, or a lathe's surface diameter
        /// (the circle its modes live on).
        /// </summary>
        private float SurfaceLength(bool alongX)
        {
            if (_lathe != null)
            {
                return 2f * Mathf.Max(_surfaceRadius, LatheMath.MinimumRadius);
            }

            return 2f * (alongX ? _surfaceHalfX : _surfaceHalfZ);
        }

        /// <summary>
        /// The free surface's own frame for this frame's pose and level: the point where the container's axis
        /// crosses the surface, the half-width of the surface along each horizontal slosh axis (its chord through
        /// that point: a tilted box's surface is longer than the box, a tilted lathe's surface is an ellipse R/cos θ
        /// long along the tilt), and the centre of those chords. A lathe's modes use the profile radius at the
        /// crossing height, so a bottle filled into its shoulder sloshes with the narrower surface's faster modes.
        /// Upright containers get exactly their own size and centre.
        /// </summary>
        private void UpdateSurfaceFrame(Transform container, Vector3 axisX, Vector3 axisZ)
        {
            Quaternion toLocal = Quaternion.Inverse(container.rotation);
            Vector3 directionX = toLocal * axisX;
            Vector3 directionZ = toLocal * axisZ;
            float forwardX;
            float backwardX;
            float forwardZ;
            float backwardZ;
            Vector3 axisPoint;
            if (_lathe != null)
            {
                float height = _lathe.Height;
                float y = FillMath.AxisCrossingHeight(_surfaceLevel, _upLocal, 0f, height, 0.5f * height);
                axisPoint = new Vector3(0f, y, 0f);
                _surfaceRadius = LatheMath.RadiusAt(_latheRadii, height, y);
                forwardX = backwardX = FillMath.CylinderHalfChord(_surfaceRadius, directionX);
                forwardZ = backwardZ = FillMath.CylinderHalfChord(_surfaceRadius, directionZ);
            }
            else
            {
                Vector3 half = _box.HalfExtents;
                float y = FillMath.AxisCrossingHeight(_surfaceLevel, _upLocal, -half.y, half.y, 0f);
                axisPoint = new Vector3(0f, y, 0f);
                _surfaceRadius = 0f;
                FillMath.BoxChord(half, axisPoint, directionX, out forwardX, out backwardX);
                FillMath.BoxChord(half, axisPoint, directionZ, out forwardZ, out backwardZ);
            }

            _surfaceAxisX = axisX;
            _surfaceAxisZ = axisZ;
            _surfaceHalfX = Mathf.Max(0.5f * (forwardX + backwardX), 1e-3f);
            _surfaceHalfZ = Mathf.Max(0.5f * (forwardZ + backwardZ), 1e-3f);
            // Volumes ignore scale, so the axis point is placed by position and rotation only.
            _surfaceAxisPoint = container.position + container.rotation * axisPoint;
            // Chord midpoints: off the axis point when a tilted box's faces cut the surface unevenly.
            _surfaceCentre = _surfaceAxisPoint + axisX * (0.5f * (forwardX - backwardX)) +
                             axisZ * (0.5f * (forwardZ - backwardZ));
        }

        /// <summary>Largest |ψ| of mode i (1 for box modes; more for higher cylinder modes).</summary>
        private float ShapeMaximum(int index)
        {
            return _lathe != null ? SloshMath.CylinderModeShapeMaximum(index) : 1f;
        }

        /// <summary>Wavenumber of mode i along an axis of the given length.</summary>
        private float Wavenumber(float axisLength, int index)
        {
            return _lathe != null
                ? SloshMath.CylinderModeWavenumber(0.5f * axisLength, index)
                : SloshMath.ModeWavenumber(axisLength, SloshMath.ModeNumber(index));
        }

        /// <summary>Contribution of a unit amplitude of mode i to the mean slope along an axis of the given length.</summary>
        private float MeanSlopeFactor(float axisLength, int index)
        {
            return _lathe != null
                ? SloshMath.CylinderModeMeanSlopeFactor(0.5f * axisLength, index)
                : SloshMath.ModeMeanSlopeFactor(axisLength, SloshMath.ModeNumber(index));
        }

        /// <summary>Integrates every mode over one frame from the tank's measured motion.</summary>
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
            drivingX -= SloshMath.RotationCouplingAcceleration(_rotationCoupling, FillDepth, localAngularAcceleration.z);
            drivingZ += SloshMath.RotationCouplingAcceleration(_rotationCoupling, FillDepth, localAngularAcceleration.x);

            // Upward acceleration, for the imperfection seed (see SloshMath.ImperfectionForcing).
            float upward = Vector3.Dot(_motion.RawLinearAcceleration, Vector3.up);

            // Exact vertical acceleration for the vertical response. Floating liquid is in free flight and does not
            // feel the container's motion, so it gets none.
            float drivingUp = _lift.Gap > 0f ? 0f : Vector3.Dot(acceleration, Vector3.up);

            DampingRatioX = AdvanceAxis(_modesX, _frequencyX, _viscousDampingX, _forcingX, _evenModesX, _evenFrequencyX,
                _evenViscousDampingX, lengthX, drivingX, upward, drivingUp, 0, true, deltaTime);
            // A lathe's symmetric modes are axisymmetric and live in the X arrays only.
            DampingRatioZ = AdvanceAxis(_modesZ, _frequencyZ, _viscousDampingZ, _forcingZ, _evenModesZ, _evenFrequencyZ,
                _evenViscousDampingZ, lengthZ, drivingZ, upward, drivingUp, 1, _lathe == null, deltaTime);
        }

        /// <summary>
        /// Advances all modes along one axis. Returns the total damping ratio used for the first mode.
        /// </summary>
        private float AdvanceAxis(SloshModeState[] modes, float[] frequency, float[] viscousDamping, float[] forcing,
            SloshModeState[] evenModes, float[] evenFrequency, float[] evenViscousDamping, float length,
            float drivingAcceleration, float upwardAcceleration, float verticalDriving, int signOffset,
            bool stepEvenModes, float deltaTime)
        {
            // Amplitude-dependent damping from the wave height at the wall relative to the tank length. The wall
            // height is bounded by the sum of mode envelopes; envelopes do not flicker through zero each swing.
            float wallHeight = 0f;
            for (int i = 0; i < ModeCount; i++)
            {
                wallHeight += SloshMath.ModeEnvelope(modes[i], frequency[i]);
            }

            for (int i = 0; i < EvenModeCount; i++)
            {
                wallHeight += SloshMath.ModeEnvelope(evenModes[i], evenFrequency[i]);
            }

            float amplitudeDamping = SloshMath.AmplitudeDamping(_amplitudeDamping, wallHeight / Mathf.Max(length, 1e-4f));

            float firstModeDamping = 0f;
            for (int i = 0; i < ModeCount; i++)
            {
                float damping = Mathf.Clamp(viscousDamping[i] + _residualDampingRatio + amplitudeDamping, 0f,
                    SloshMath.MaximumDampingRatio);
                if (i == 0)
                {
                    firstModeDamping = damping;
                }

                // β̈ + 2ζωβ̇ + ω²β = Qₘ·a (+ the tiny vertical imperfection seed). ω² ∝ g_eff, so vertical shaking
                // also modulates the restoring force: the parametric (Mathieu) term.
                float seed = SloshMath.ImperfectionForcing(_verticalImperfection, upwardAcceleration, i + signOffset);
                SloshMath.StepMode(ref modes[i], frequency[i], damping, forcing[i] * drivingAcceleration + seed,
                    deltaTime);
            }

            if (stepEvenModes)
            {
                // A box shares the vertical response between its two axes; a lathe's axisymmetric modes take it all.
                float axisShare = _lathe != null ? 1f : 0.5f;
                for (int i = 0; i < EvenModeCount; i++)
                {
                    float damping = Mathf.Clamp(evenViscousDamping[i] + _residualDampingRatio + amplitudeDamping, 0f,
                        SloshMath.MaximumDampingRatio);
                    // No horizontal forcing for symmetric modes: the vertical response, the seed and the parametric
                    // term drive them.
                    float seed = SloshMath.ImperfectionForcing(_verticalImperfection, upwardAcceleration,
                        i + 1 + signOffset);
                    float weight = axisShare * (_lathe != null
                        ? SloshMath.CylinderAxisymmetricResponseWeight(i)
                        : SloshMath.EvenModeResponseWeight(i));
                    float response = SloshMath.VerticalResponseForcing(_verticalResponse, weight, 0.5f * length,
                        EvenWavenumber(length, i), FillDepth, verticalDriving);
                    SloshMath.StepMode(ref evenModes[i], evenFrequency[i], damping, seed + response, deltaTime);
                }
            }

            return firstModeDamping;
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

        private static float ClampVerticalResponse(float value)
        {
            // 0 is ideal-fluid theory; at 1 a 1 g lift would hold the edges a whole half width up (the soft limits
            // would cut it off long before).
            return Mathf.Clamp(value, 0f, 1f);
        }

        private static float ClampViscosity(float value)
        {
            // Zero viscosity would mean no viscous damping at all; 1 m²/s is far beyond any pourable liquid and the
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
            // 0 = ideal tank (vertical shaking cannot start waves); above 0.01 the seed itself would be visible.
            _verticalImperfection = Mathf.Clamp(_verticalImperfection, 0f, 0.01f);
            _verticalResponse = ClampVerticalResponse(_verticalResponse);
            // 0 = landings make no splash; beyond 2 every small hop would throw the surface to its limits.
            _landingSplash = Mathf.Clamp(_landingSplash, 0f, 2f);
            // 0 disables the heuristic; beyond 2 rotation would dominate translation unrealistically.
            _rotationCoupling = Mathf.Clamp(_rotationCoupling, 0f, 2f);
            // Below 1° the liquid could barely move; at 89° tan() explodes and the surface could stand vertical.
            _maxSlopeDegrees = Mathf.Clamp(_maxSlopeDegrees, 1f, 89f);
        }

        private void OnDrawGizmosSelected()
        {
            if (_volume == null)
            {
                // Edit mode: look the container up for drawing only.
                _box = GetComponent<BoxTankVolume>();
                _lathe = GetComponent<LatheTankVolume>();
                // Unity's "missing component" objects are not C# null, so compare with Unity's == null.
                if (_lathe != null)
                {
                    _box = null;
                    _volume = _lathe;
                }
                else if (_box != null)
                {
                    _lathe = null;
                    _volume = _box;
                }
                else
                {
                    _box = null;
                    _lathe = null;
                    return;
                }
            }

            Vector3 center = ContainerCenter();
            UpdateRestLevel(ContainerTransform.rotation);
            Vector3 point = Application.isPlaying
                ? SurfacePoint
                : new Vector3(center.x, ContainerTransform.position.y + (float)_level, center.z);
            Vector3 normal = Application.isPlaying ? SurfaceNormal : Vector3.up;

            // Cyan: the mean surface plane as a square sized to the surface (in edit mode, the container footprint).
            float footprint = _lathe != null ? 2f * _lathe.MaxRadius : Mathf.Max(_box.InnerSize.x, _box.InnerSize.z);
            float size = Application.isPlaying ? 2f * Mathf.Max(_surfaceHalfX, _surfaceHalfZ) : footprint;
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
                float x = (i / (float)segments - 0.5f) * 2f * _surfaceHalfX;
                Vector3 onPlane = new Vector3(_surfaceCentre.x, point.y, _surfaceCentre.z) + _surfaceAxisX * x;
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
