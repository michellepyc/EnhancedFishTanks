using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// State of one sloshing axis: the slope of the mean free surface along that axis and its rate of change.
    /// </summary>
    /// <remarks>
    /// The slope s is dimensionless (rise over run, i.e. tan of the surface tilt angle). Positive s means the
    /// surface rises towards the axis' positive direction.
    /// </remarks>
    public struct SloshAxisState
    {
        /// <summary>Surface slope along the axis (dimensionless).</summary>
        public float Slope;

        /// <summary>Rate of change of the slope (1/s).</summary>
        public float SlopeRate;

        /// <summary>True when both values are finite numbers.</summary>
        public bool IsFinite => float.IsFinite(Slope) && float.IsFinite(SlopeRate);
    }

    /// <summary>
    /// Pure math for the liquid slosh model: an equivalent mechanical model of the first sloshing mode, applied
    /// independently on a container's two horizontal axes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Model (after Dodge 2000, "The New Dynamic Behavior of Liquids in Moving Containers", SwRI): the first
    /// antisymmetric sloshing mode behaves like a damped oscillator driven by the container's horizontal
    /// acceleration a. Written for the surface slope s:
    /// </para>
    /// <para>  s̈ + 2ζω ṡ + ω² s = −(ω²/g) · a</para>
    /// <para>
    /// Under constant acceleration this settles at s = −a/g, the quasi-static tilt of liquid in an accelerating
    /// container (the surface lies perpendicular to the effective gravity g − a).
    /// </para>
    /// <para>
    /// <c>LiquidSlosh</c> owns the per-tank state and calls these functions each frame; keeping them static and
    /// free of Unity objects lets EditMode tests check frequencies, steady state, decay and frame-rate independence.
    /// </para>
    /// </remarks>
    public static class SloshMath
    {
        /// <summary>Standard gravity, m/s².</summary>
        public const float Gravity = 9.81f;

        /// <summary>Kinematic viscosity of water at about 20 °C, m²/s (reference for the damping scaling).</summary>
        public const float WaterKinematicViscosity = 1.0e-6f;

        /// <summary>
        /// First zero of J₁′, the derivative of the Bessel function J₁: sets the first antisymmetric sloshing mode
        /// of an upright circular cylinder (Dodge 2000).
        /// </summary>
        public const float CylinderFirstModeRoot = 1.8412f;

        /// <summary>Shallowest fill depth used in the frequency formulas (m); below it they degenerate to zero.</summary>
        public const float MinimumDepth = 0.005f;

        /// <summary>Largest allowed damping ratio. Beyond 2 the liquid is so overdamped that more makes no visible difference.</summary>
        public const float MaximumDampingRatio = 2f;

        /// <summary>Longest integration sub-step, in seconds.</summary>
        public const float MaximumSubstep = 1f / 240f;

        /// <summary>
        /// Natural angular frequency (rad/s) of the first sloshing mode along an axis of a rectangular tank.
        /// </summary>
        /// <remarks>
        /// ω² = (π g / L) · tanh(π h / L) (Dodge 2000, rectangular tank, first antisymmetric mode). Deep liquid
        /// (h ≫ L) gives ω² → πg/L; shallow liquid slows the slosh down via the tanh.
        /// </remarks>
        /// <param name="length">Tank length along the axis, L (m).</param>
        /// <param name="depth">Liquid depth, h (m); clamped to at least <see cref="MinimumDepth"/>.</param>
        public static float RectangularFrequency(float length, float depth)
        {
            float l = Mathf.Max(length, 1e-4f);
            float h = Mathf.Max(depth, MinimumDepth);
            return Mathf.Sqrt(Mathf.PI * Gravity / l * Tanh(Mathf.PI * h / l));
        }

        /// <summary>
        /// Natural angular frequency (rad/s) of the first sloshing mode of an upright circular cylinder.
        /// </summary>
        /// <remarks>ω² = (ξ₁₁ g / R) · tanh(ξ₁₁ h / R), ξ₁₁ = 1.8412 (Dodge 2000, upright cylindrical tank).</remarks>
        /// <param name="radius">Cylinder radius, R (m).</param>
        /// <param name="depth">Liquid depth, h (m); clamped to at least <see cref="MinimumDepth"/>.</param>
        public static float CylindricalFrequency(float radius, float depth)
        {
            float r = Mathf.Max(radius, 1e-4f);
            float h = Mathf.Max(depth, MinimumDepth);
            return Mathf.Sqrt(CylinderFirstModeRoot * Gravity / r * Tanh(CylinderFirstModeRoot * h / r));
        }

        /// <summary>
        /// Viscous damping ratio of the first sloshing mode along one axis of a rectangular tank, from the laminar
        /// boundary layer on the wetted walls and bottom (Keulegan 1959, as given by Faltinsen &amp; Timokha 2009).
        /// </summary>
        /// <remarks>
        /// <para>  ζ = √(ν / (2 w² ω)) · [ w/b + 1 + 2π(½ − h/w) / sinh(2πh/w) ]</para>
        /// <para>
        /// w is the length along the sloshing direction, b the breadth across it, h the depth. The w/b term is the
        /// two side walls parallel to the motion, the 1 the end walls, the last term the bottom. Theory gives a lower
        /// bound: experiments measure about 1.5× more (Bäuerlein &amp; Avila 2021, 0.5 m water tank: 8.4·10⁻³ measured
        /// against 5.57·10⁻³ predicted), because it omits bulk, surface-tension and free-surface effects.
        /// </para>
        /// </remarks>
        /// <param name="kinematicViscosity">ν (m²/s).</param>
        /// <param name="length">Tank length along the sloshing direction, w (m).</param>
        /// <param name="breadth">Tank breadth across the sloshing direction, b (m).</param>
        /// <param name="depth">Liquid depth, h (m); clamped to at least <see cref="MinimumDepth"/>.</param>
        /// <param name="naturalFrequency">ω of the mode (rad/s).</param>
        public static float RectangularViscousDamping(float kinematicViscosity, float length, float breadth,
            float depth, float naturalFrequency)
        {
            float nu = Mathf.Max(kinematicViscosity, 0f);
            float w = Mathf.Max(length, 1e-4f);
            float b = Mathf.Max(breadth, 1e-4f);
            float h = Mathf.Max(depth, MinimumDepth);
            float omega = Mathf.Max(naturalFrequency, 1e-3f);
            float bottom = 2f * Mathf.PI * (0.5f - h / w) / Sinh(2f * Mathf.PI * h / w);
            return Mathf.Sqrt(nu / (2f * w * w * omega)) * (w / b + 1f + bottom);
        }

        /// <summary>
        /// Viscous damping ratio of the first sloshing mode of an upright, flat-bottomed circular cylinder
        /// (Stephens et al. 1962, Dodge 2000 eq. 2.7a).
        /// </summary>
        /// <remarks>
        /// <para>  ζ = 0.83 · √Re₁ · tanh(1.84 h/R) · [1 + 2(1 − h/R) / cosh(3.68 h/R)],   Re₁ = ν / (g^½ R^(3/2))</para>
        /// <para>
        /// Re₁ is an inverse Reynolds number based on the velocity scale √(gR). Measured damping matches this
        /// correlation while the wave height at the wall stays below about 0.1R (Dodge 2000, §2).
        /// </para>
        /// </remarks>
        /// <param name="kinematicViscosity">ν (m²/s).</param>
        /// <param name="radius">Cylinder radius, R (m).</param>
        /// <param name="depth">Liquid depth, h (m); clamped to at least <see cref="MinimumDepth"/>.</param>
        public static float CylindricalViscousDamping(float kinematicViscosity, float radius, float depth)
        {
            float r = Mathf.Max(radius, 1e-4f);
            float depthRatio = Mathf.Max(depth, MinimumDepth) / r;
            float inverseReynolds = Mathf.Max(kinematicViscosity, 0f) / (Mathf.Sqrt(Gravity) * Mathf.Pow(r, 1.5f));
            return 0.83f * Mathf.Sqrt(inverseReynolds) * Tanh(1.84f * depthRatio) *
                   (1f + 2f * (1f - depthRatio) / Cosh(3.68f * depthRatio));
        }

        /// <summary>
        /// Damping ratio from viscous dissipation in the body of the liquid: ζ = 2νk² / ω.
        /// </summary>
        /// <remarks>
        /// A gravity wave of wavenumber k loses amplitude at the rate 2νk² to internal viscous stresses (Lamb 1932,
        /// §348). Negligible for water in large tanks; it matters for viscous liquids in small containers (honey
        /// in a bottle), where it exceeds the boundary-layer term.
        /// </remarks>
        /// <param name="kinematicViscosity">ν (m²/s).</param>
        /// <param name="wavenumber">k of the mode (1/m): π/L for a rectangular tank, 1.8412/R for a cylinder.</param>
        /// <param name="naturalFrequency">ω of the mode (rad/s).</param>
        public static float BulkViscousDamping(float kinematicViscosity, float wavenumber, float naturalFrequency)
        {
            return 2f * Mathf.Max(kinematicViscosity, 0f) * wavenumber * wavenumber /
                   Mathf.Max(naturalFrequency, 1e-3f);
        }

        /// <summary>
        /// Extra damping ratio from large-amplitude effects (steep run-up at the walls, wave breaking, splashing):
        /// ζ = c · A/2, where A is the slope amplitude, so A/2 is the wave height at the wall relative to the tank
        /// length.
        /// </summary>
        /// <remarks>
        /// Linear viscous theory holds only for small waves; experiments find damping rising with amplitude as the
        /// motion becomes steep and breaks (Dodge 2000: noticeably nonlinear above a wall amplitude of about 10 % of
        /// the tank size; Bäuerlein &amp; Avila 2021). Modelling that rise as proportional to amplitude follows the
        /// amplitude-dependent damping used in equivalent mechanical models of sloshing tanks. The coefficient c
        /// has no universal value: it is a tuning parameter, see the write-up.
        /// </remarks>
        /// <param name="coefficient">c (dimensionless).</param>
        /// <param name="slopeAmplitude">Envelope amplitude A of the slope oscillation (dimensionless).</param>
        public static float AmplitudeDamping(float coefficient, float slopeAmplitude)
        {
            return Mathf.Max(coefficient, 0f) * 0.5f * Mathf.Abs(slopeAmplitude);
        }

        /// <summary>
        /// Envelope amplitude of an oscillator from its state: A = √(s² + (ṡ/ω)²). For s = A·cos(ωt) this equals
        /// A at every instant, so it measures how big the slosh is without flickering through zero each swing.
        /// </summary>
        public static float SlopeAmplitude(SloshAxisState state, float naturalFrequency)
        {
            float rateTerm = state.SlopeRate / Mathf.Max(naturalFrequency, 1e-3f);
            return Mathf.Sqrt(state.Slope * state.Slope + rateTerm * rateTerm);
        }

        /// <summary>
        /// Soft limit on the displayed slope: s_max · tanh(s / s_max). Linear for small slopes, never reaching
        /// ±s_max, so the surface can tilt a lot but never flips over.
        /// </summary>
        /// <param name="slope">Unclamped slope.</param>
        /// <param name="maxSlope">Limit s_max (positive; tan of the largest tilt angle).</param>
        public static float SoftClampSlope(float slope, float maxSlope)
        {
            float limit = Mathf.Max(maxSlope, 1e-4f);
            return limit * Tanh(slope / limit);
        }

        /// <summary>
        /// Height of the curved first-mode surface above the mean (tilted) plane, at position x across a tank of
        /// half length h along one axis (m).
        /// </summary>
        /// <remarks>
        /// <para>
        /// The first antisymmetric sloshing mode of a rectangular tank has the free-surface shape
        /// η(x) = A·sin(πx/L) (Dodge 2000), not a straight line. Choosing A = s·L/2 makes it meet the walls at the
        /// same heights as the plane of slope s, so the offset from the plane is
        /// </para>
        /// <para>  δ(x) = s·(h·sin(πx/(2h)) − x),   h = L/2</para>
        /// <para>
        /// It is zero at the centre and at both walls, odd in x (so it adds no volume), and at most about
        /// 0.105·|s|·L in magnitude. Outside the tank x is clamped, so the offset is zero there. The liquid shader
        /// evaluates the same expression (LiquidCommon.hlsl, SurfaceOffset).
        /// </para>
        /// </remarks>
        /// <param name="slope">Mean slope s along the axis.</param>
        /// <param name="halfLength">Half the tank length along the axis, h (m).</param>
        /// <param name="x">Position across the tank, measured from its centre (m).</param>
        public static float FirstModeOffset(float slope, float halfLength, float x)
        {
            float h = Mathf.Max(halfLength, 1e-4f);
            float q = Mathf.Clamp(x, -h, h);
            return slope * (h * Mathf.Sin(0.5f * Mathf.PI * q / h) - q);
        }

        /// <summary>
        /// Scales both slopes down (softly) so the sloshing surface never rises above the container's top or sinks
        /// below its floor.
        /// </summary>
        /// <remarks>
        /// With slopes s_x, s_z about the fill point, the surface's highest corner sits |s_x|·L_x/2 + |s_z|·L_z/2
        /// above the mean level (the same holds for the curved first-mode shape, which meets the walls at the
        /// plane's heights). Keeping that rise below the headroom h_r — the smaller of the gaps to the top and to the
        /// floor — means the surface is never cut off by the container, so no liquid appears to vanish at the high
        /// side and the antisymmetric tilt stays volume-neutral. The rise is limited with the same tanh curve as
        /// <see cref="SoftClampSlope"/>, so the limit is approached smoothly and never exceeded.
        /// </remarks>
        /// <param name="slopeX">Slope along X, scaled in place.</param>
        /// <param name="slopeZ">Slope along Z, scaled in place.</param>
        /// <param name="halfLengthX">Half the container length along X (m).</param>
        /// <param name="halfLengthZ">Half the container length along Z (m).</param>
        /// <param name="headroom">Smaller of the gaps from the mean level to the top and to the floor (m).</param>
        public static void ClampSlopesToHeadroom(ref float slopeX, ref float slopeZ, float halfLengthX,
            float halfLengthZ, float headroom)
        {
            float rise = Mathf.Abs(slopeX) * Mathf.Max(halfLengthX, 0f) + Mathf.Abs(slopeZ) * Mathf.Max(halfLengthZ, 0f);
            if (!(rise > 1e-9f))
            {
                return;
            }

            // A full (or empty) container has no room to slosh; 0.1 mm keeps the division well defined.
            float limit = Mathf.Max(headroom, 1e-4f);
            float scale = SoftClampSlope(rise, limit) / rise;
            slopeX *= scale;
            slopeZ *= scale;
        }

        /// <summary>
        /// Number of equal sub-steps needed to advance <paramref name="deltaTime"/> with steps no longer than
        /// min(<see cref="MaximumSubstep"/>, 0.1/ω).
        /// </summary>
        /// <remarks>
        /// 0.1/ω keeps about 60 steps per oscillation period, so the integrator stays accurate for small,
        /// fast-sloshing containers (a cup sloshes at ω ≈ 21 rad/s).
        /// </remarks>
        public static int SubstepCount(float deltaTime, float naturalFrequency)
        {
            float maxStep = Mathf.Min(MaximumSubstep, 0.1f / Mathf.Max(naturalFrequency, 1e-3f));
            return Mathf.Max(1, Mathf.CeilToInt(deltaTime / maxStep));
        }

        /// <summary>
        /// Advances one sloshing axis by <paramref name="deltaTime"/> with the driving acceleration held constant.
        /// </summary>
        /// <remarks>
        /// Integrates s̈ = −2ζω ṡ − ω² s − (ω²/g)·a with semi-implicit (symplectic) Euler: the rate is updated
        /// first and the new rate moves the slope. It is stable for ωh &lt; 2 and accurate at the ωh ≤ 0.1 used here,
        /// and sub-stepping by time (not by frame) makes the result independent of the frame rate.
        /// </remarks>
        /// <param name="state">Axis state, updated in place.</param>
        /// <param name="naturalFrequency">ω (rad/s).</param>
        /// <param name="dampingRatio">ζ (dimensionless).</param>
        /// <param name="drivingAcceleration">a, the container's acceleration along the axis (m/s²).</param>
        /// <param name="deltaTime">Time to advance (s). Non-positive values do nothing.</param>
        public static void Step(ref SloshAxisState state, float naturalFrequency, float dampingRatio,
            float drivingAcceleration, float deltaTime)
        {
            if (!(deltaTime > 0f))
            {
                return;
            }

            int substeps = SubstepCount(deltaTime, naturalFrequency);
            float h = deltaTime / substeps;
            float omegaSquared = naturalFrequency * naturalFrequency;
            float damping = 2f * dampingRatio * naturalFrequency;
            // Right-hand side forcing −(ω²/g)·a, constant over this call.
            float forcing = -omegaSquared / Gravity * drivingAcceleration;

            float slope = state.Slope;
            float rate = state.SlopeRate;
            for (int i = 0; i < substeps; i++)
            {
                float slopeAcceleration = forcing - damping * rate - omegaSquared * slope;
                rate += slopeAcceleration * h;
                slope += rate * h;
            }

            state.Slope = slope;
            state.SlopeRate = rate;
        }

        /// <summary>
        /// Heuristic extra driving acceleration from angular acceleration about the OTHER horizontal axis.
        /// </summary>
        /// <remarks>
        /// HEURISTIC, tunable. When a tank rotates, its walls at the height of the liquid's free surface move
        /// tangentially relative to the measured liquid centre. Treating the liquid at half its depth (h/2) as
        /// a point at that lever arm, rotation with angular acceleration α contributes a tangential acceleration
        /// of magnitude (h/2)·α. The coupling factor scales it (0 disables it). This is not part of Dodge's model;
        /// see the write-up's limitations section.
        /// </remarks>
        /// <param name="coupling">Coupling factor (dimensionless, default 0.5).</param>
        /// <param name="depth">Liquid depth h (m).</param>
        /// <param name="angularAcceleration">Angular acceleration about the perpendicular horizontal axis (rad/s²).</param>
        /// <returns>Extra acceleration (m/s²) to add to the axis' driving acceleration.</returns>
        public static float RotationCouplingAcceleration(float coupling, float depth, float angularAcceleration)
        {
            return coupling * 0.5f * Mathf.Max(depth, 0f) * angularAcceleration;
        }

        /// <summary>Hyperbolic sine, saturating beyond |x| = 40 (where it already exceeds 10¹⁷) to stay finite.</summary>
        public static float Sinh(float x)
        {
            float clamped = Mathf.Clamp(x, -40f, 40f);
            return 0.5f * (Mathf.Exp(clamped) - Mathf.Exp(-clamped));
        }

        /// <summary>Hyperbolic cosine, saturating beyond |x| = 40 to stay finite.</summary>
        public static float Cosh(float x)
        {
            float clamped = Mathf.Clamp(x, -40f, 40f);
            return 0.5f * (Mathf.Exp(clamped) + Mathf.Exp(-clamped));
        }

        /// <summary>Hyperbolic tangent that stays finite for any finite input (saturates beyond |x| = 20).</summary>
        public static float Tanh(float x)
        {
            if (x > 20f)
            {
                return 1f;
            }

            if (x < -20f)
            {
                return -1f;
            }

            float e2x = Mathf.Exp(2f * x);
            return (e2x - 1f) / (e2x + 1f);
        }
    }
}
