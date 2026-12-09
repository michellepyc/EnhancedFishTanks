using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// State of one sloshing mode: its amplitude and the amplitude's rate of change.
    /// </summary>
    /// <remarks>
    /// For a rectangular tank the amplitude β is in metres (the mode's surface height at the wall). The same
    /// oscillator is used for any linear mode.
    /// </remarks>
    public struct SloshModeState
    {
        /// <summary>Mode amplitude β (m).</summary>
        public float Amplitude;

        /// <summary>Rate of change of the amplitude (m/s).</summary>
        public float Rate;

        /// <summary>True when both values are finite numbers.</summary>
        public bool IsFinite => float.IsFinite(Amplitude) && float.IsFinite(Rate);
    }

    /// <summary>
    /// Liquid that has lifted off the container floor: the height of the air gap under it and how fast that gap is
    /// changing, both relative to the container and along world up.
    /// </summary>
    public struct LiftOffState
    {
        /// <summary>Height of the air gap between the container's lowest point and the liquid (m, ≥ 0).</summary>
        public float Gap;

        /// <summary>Rate of change of the gap (m/s): positive while the liquid rises away from the floor.</summary>
        public float Velocity;
    }

    /// <summary>
    /// Pure math for the liquid slosh model: linear sloshing modes of a container, each a damped oscillator driven
    /// by the container's motion.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Linear potential-flow theory (Faltinsen &amp; Timokha 2009; Dodge 2000) writes the free surface of liquid in
    /// a rectangular tank of length L as a sum of standing-wave modes, η(x, t) = Σ βₘ(t)·ψₘ(x), with
    /// ψₘ(x) = cos(mπ(x + L/2)/L), wavenumber kₘ = mπ/L and natural frequency ωₘ² = g·kₘ·tanh(kₘh). When the tank
    /// accelerates horizontally with a(t), each mode obeys
    /// </para>
    /// <para>  β̈ₘ + 2ζₘωₘ β̇ₘ + ωₘ² βₘ = Qₘ · a,   Qₘ = kₘ tanh(kₘh) · xₘ,</para>
    /// <para>
    /// where −xₘ is the projection of x onto ψₘ (xₘ = 4L/(m²π²) for odd m, 0 for even m), so only the odd,
    /// antisymmetric modes respond. Under constant acceleration all modes together settle on the quasi-static
    /// tilted plane η = −(a/g)·x, because the projections sum to x.
    /// </para>
    /// <para>
    /// <c>LiquidSlosh</c> owns the per-tank state and calls these functions each frame; keeping them static and
    /// free of Unity objects lets EditMode tests check frequencies, steady state, decay, damping formulas and
    /// frame-rate independence.
    /// </para>
    /// </remarks>
    public static class SloshMath
    {
        /// <summary>Standard gravity, m/s².</summary>
        public const float Gravity = 9.81f;

        /// <summary>Kinematic viscosity of water at about 20 °C, m²/s.</summary>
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
        /// Number of modes simulated per horizontal axis of a rectangular tank: the odd modes m = 1, 3, 5, 7.
        /// Four modes capture 99.99 % of the quasi-static tilt (Σ 1/m⁴ over them is 0.9999 of the infinite sum)
        /// and fit in one float4 shader property.
        /// </summary>
        public const int ModesPerAxis = 4;

        /// <summary>Lowest effective gravity allowed, as a fraction of g (see <see cref="EffectiveGravity"/>).</summary>
        public const float MinimumGravityFraction = 0.2f;

        /// <summary>Highest effective gravity allowed, as a multiple of g.</summary>
        public const float MaximumGravityFactor = 3f;

        /// <summary>Mode number m of the i-th simulated mode: 1, 3, 5, 7.</summary>
        public static int ModeNumber(int index)
        {
            return 2 * index + 1;
        }

        /// <summary>Wavenumber kₘ = mπ/L (1/m) of mode m along a tank of length L.</summary>
        public static float ModeWavenumber(float length, int modeNumber)
        {
            return modeNumber * Mathf.PI / Mathf.Max(length, 1e-4f);
        }

        /// <summary>
        /// Natural angular frequency (rad/s) of a mode with wavenumber k in liquid of depth h:
        /// ω² = g·k·tanh(kh), the linear dispersion relation for gravity waves in finite depth.
        /// </summary>
        /// <param name="gravity">Effective gravity (m/s²).</param>
        /// <param name="wavenumber">k (1/m).</param>
        /// <param name="depth">Liquid depth, h (m); clamped to at least <see cref="MinimumDepth"/>.</param>
        public static float ModeFrequency(float gravity, float wavenumber, float depth)
        {
            float h = Mathf.Max(depth, MinimumDepth);
            return Mathf.Sqrt(Mathf.Max(gravity, 0f) * wavenumber * Tanh(wavenumber * h));
        }

        /// <summary>
        /// Natural angular frequency (rad/s) of the first sloshing mode along an axis of a rectangular tank, under
        /// standard gravity.
        /// </summary>
        /// <remarks>
        /// ω² = (π g / L) · tanh(π h / L) (Dodge 2000, rectangular tank, first antisymmetric mode): the m = 1 case
        /// of <see cref="ModeFrequency"/>.
        /// </remarks>
        public static float RectangularFrequency(float length, float depth)
        {
            return ModeFrequency(Gravity, ModeWavenumber(length, 1), depth);
        }

        /// <summary>
        /// Natural angular frequency (rad/s) of the first sloshing mode of an upright circular cylinder.
        /// </summary>
        /// <remarks>ω² = (ξ₁₁ g / R) · tanh(ξ₁₁ h / R), ξ₁₁ = 1.8412 (Dodge 2000, upright cylindrical tank).</remarks>
        public static float CylindricalFrequency(float radius, float depth)
        {
            return ModeFrequency(Gravity, CylinderFirstModeRoot / Mathf.Max(radius, 1e-4f), depth);
        }

        /// <summary>
        /// Gravity felt by the liquid in a tank that accelerates vertically: g_eff = g + a_up, clamped to
        /// [0.2 g, 3 g].
        /// </summary>
        /// <remarks>
        /// In the tank's frame the liquid feels gravity plus the opposite of the tank's acceleration. Lifting the
        /// tank stiffens the slosh (higher ω); dropping it softens it, and in free fall the restoring force
        /// vanishes. Because every mode's ω² is proportional to g_eff, shaking the tank up and down modulates the
        /// restoring force periodically: each mode then obeys a damped Mathieu equation and grows when the shaking
        /// is near twice its frequency and its amplitude exceeds a/g ≈ 4ζ — Faraday waves (Benjamin &amp; Ursell
        /// 1954). The clamp keeps the model away from free fall and violent jolts, where a linear model of a liquid
        /// that would leave the floor no longer applies.
        /// </remarks>
        /// <param name="upwardAcceleration">The tank's acceleration along world up (m/s²).</param>
        public static float EffectiveGravity(float upwardAcceleration)
        {
            return Mathf.Clamp(Gravity + upwardAcceleration, MinimumGravityFraction * Gravity,
                MaximumGravityFactor * Gravity);
        }

        /// <summary>
        /// Mode shape ψₘ(x) = cos(mπ(x + L/2)/L) of a rectangular tank of length L, with x measured from the tank
        /// centre and clamped to the tank. Dimensionless; ±1 at the walls.
        /// </summary>
        public static float ModeShape(float length, int modeNumber, float x)
        {
            float l = Mathf.Max(length, 1e-4f);
            float q = Mathf.Clamp(x, -0.5f * l, 0.5f * l);
            return Mathf.Cos(modeNumber * Mathf.PI * (q + 0.5f * l) / l);
        }

        /// <summary>Spatial derivative dψₘ/dx = −(mπ/L)·sin(mπ(x + L/2)/L) (1/m), zero outside the tank.</summary>
        public static float ModeShapeSlope(float length, int modeNumber, float x)
        {
            float l = Mathf.Max(length, 1e-4f);
            if (x < -0.5f * l || x > 0.5f * l)
            {
                return 0f;
            }

            float k = modeNumber * Mathf.PI / l;
            return -k * Mathf.Sin(k * (x + 0.5f * l));
        }

        /// <summary>
        /// Forcing coefficient Qₘ of mode m: βₘ responds to horizontal acceleration a with
        /// β̈ + 2ζωβ̇ + ω²β = Qₘ·a. Qₘ = k tanh(kh) · 4L/(m²π²) for odd m, 0 for even m (m⁻² from the projection of
        /// x onto ψₘ). Qₘ is dimensionless (k in 1/m times L in m), so β̈ (m/s²) = Qₘ · a (m/s²).
        /// </summary>
        public static float ModeForcingCoefficient(float length, int modeNumber, float depth)
        {
            if (modeNumber % 2 == 0)
            {
                return 0f;
            }

            float l = Mathf.Max(length, 1e-4f);
            float k = ModeWavenumber(l, modeNumber);
            float h = Mathf.Max(depth, MinimumDepth);
            return k * Tanh(k * h) * 4f * l / (modeNumber * modeNumber * Mathf.PI * Mathf.PI);
        }

        /// <summary>
        /// Contribution of a unit amplitude of mode m to the least-squares best-fit (mean) surface slope:
        /// ∫x·ψₘ dx / ∫x² dx = −24/(m²π²L) for odd m, 0 for even m.
        /// </summary>
        public static float ModeMeanSlopeFactor(float length, int modeNumber)
        {
            if (modeNumber % 2 == 0)
            {
                return 0f;
            }

            return -24f / (modeNumber * modeNumber * Mathf.PI * Mathf.PI * Mathf.Max(length, 1e-4f));
        }

        /// <summary>
        /// ξₙ, the n-th root of J₁′ (index 0..3: 1.8412, 5.3314, 8.5363, 11.7060). Sets the n-th antisymmetric
        /// sloshing mode of an upright circular cylinder: kₙ = ξₙ/R (Dodge 2000; Abramowitz &amp; Stegun table 9.5).
        /// </summary>
        public static float CylinderModeRoot(int index)
        {
            switch (index)
            {
                case 0: return 1.8412f;
                case 1: return 5.3314f;
                case 2: return 8.5363f;
                default: return 11.7060f;
            }
        }

        /// <summary>J₁(ξₙ) for the four simulated cylinder modes, used to normalise their shapes to ±1 at the wall.</summary>
        public static float CylinderModeWallValue(int index)
        {
            switch (index)
            {
                case 0: return 0.581865f;
                case 1: return -0.346126f;
                case 2: return 0.273300f;
                default: return -0.233304f;
            }
        }

        /// <summary>Largest |J₁| anywhere (at x ≈ 1.8412); bounds the interior peaks of the normalised shapes.</summary>
        public const float BesselJ1Maximum = 0.58187f;

        /// <summary>
        /// Number of symmetric modes simulated per container: for a box the even modes m = 2, 4 along each axis,
        /// for a cylinder the first two axisymmetric ("breathing") modes. Horizontal shaking cannot drive them; only
        /// vertical shaking can, parametrically (Faraday waves).
        /// </summary>
        public const int EvenModesPerAxis = 2;

        /// <summary>Mode number m of the i-th even box mode: 2, 4.</summary>
        public static int EvenModeNumber(int index)
        {
            return 2 * index + 2;
        }

        /// <summary>
        /// λₙ, the n-th zero of J₁ (index 0..1: 3.8317, 7.0156): the axisymmetric sloshing modes of an upright
        /// cylinder have shape J₀(λₙr/R), which meets the wall with zero slope because J₀′ = −J₁ vanishes there.
        /// </summary>
        public static float CylinderAxisymmetricRoot(int index)
        {
            return index == 0 ? 3.8317f : 7.0156f;
        }

        /// <summary>J₀(λₙ) for the two axisymmetric cylinder modes, used to normalise their shapes to 1 at the wall.</summary>
        public static float CylinderAxisymmetricWallValue(int index)
        {
            return index == 0 ? -0.402759f : 0.300116f;
        }

        /// <summary>
        /// Normalised axisymmetric cylinder mode ψ = J₀(λₙr/R)/J₀(λₙ), r clamped to R. 1 at the wall; its
        /// integral over the disc is zero (∫J₀(λr)r dr = R J₁(λR)/λ = 0), so it adds no volume.
        /// </summary>
        public static float CylinderAxisymmetricShape(float radius, int index, float r)
        {
            float clampedR = Mathf.Min(Mathf.Abs(r), Mathf.Max(radius, 1e-4f));
            return BesselJ0(CylinderAxisymmetricRoot(index) * clampedR / Mathf.Max(radius, 1e-4f)) /
                   CylinderAxisymmetricWallValue(index);
        }

        /// <summary>Largest |ψ| of an axisymmetric mode: at the centre, 1/|J₀(λₙ)| (2.48 and 3.33).</summary>
        public static float CylinderAxisymmetricShapeMaximum(int index)
        {
            return 1f / Mathf.Abs(CylinderAxisymmetricWallValue(index));
        }

        /// <summary>
        /// Small forcing that vertical acceleration leaks into every mode: F = ε · a_up · s, with a fixed sign s.
        /// </summary>
        /// <remarks>
        /// IMPERFECTION MODEL. In an ideal linear tank, shaking straight up and down cannot start waves from a flat
        /// surface; it can only amplify waves already there (parametric resonance, see <see cref="EffectiveGravity"/>).
        /// Real tanks always have tiny disturbances — the meniscus at the walls, slight misalignment — which is how
        /// Faraday waves begin. ε (about 10⁻³) reproduces that seed: a few tenths of a millimetre, invisible on its
        /// own, which the parametric term then amplifies only when the shaking is strong enough and at about twice a
        /// mode's frequency. A still tank (a_up = 0) receives exactly nothing.
        /// </remarks>
        /// <param name="coupling">ε (dimensionless).</param>
        /// <param name="upwardAcceleration">The tank's upward acceleration (m/s²).</param>
        /// <param name="modeIndex">Index used to alternate the sign so neighbouring modes are seeded differently.</param>
        public static float ImperfectionForcing(float coupling, float upwardAcceleration, int modeIndex)
        {
            float sign = modeIndex % 2 == 0 ? 1f : -1f;
            return coupling * upwardAcceleration * sign;
        }

        /// <summary>
        /// Forcing (m/s²) of a symmetric mode by the container's vertical acceleration: the "vertical response".
        /// </summary>
        /// <remarks>
        /// <para>
        /// PHENOMENOLOGICAL. Linear potential-flow theory has no direct coupling here: in an ideal container a level
        /// surface stays level when gravity gets stronger or weaker, and vertical motion acts only through the
        /// parametric term (see <see cref="EffectiveGravity"/>). Liquid in a hand-held container does react at once:
        /// the meniscus and the boundary layer are dragged along with the walls, and a hand never moves exactly
        /// vertically. So the edges climb when the container is lifted and drop when it is lowered, and the surface
        /// then rings at the liquid's own frequency (honey barely moves, water wobbles).
        /// </para>
        /// <para>
        /// F = c·w·ℓ·k·tanh(kh)·a_up. Since ω² = g_eff·k·tanh(kh), a steady upward acceleration holds the mode at
        /// β = c·w·ℓ·a_up / g_eff: a fraction c of the container's half width ℓ per g, walls up for positive β
        /// (lifting). The weight w (see <see cref="EvenModeResponseWeight"/>) gives shorter modes less.
        /// </para>
        /// </remarks>
        /// <param name="response">Strength c (dimensionless; 0 = ideal-fluid theory).</param>
        /// <param name="weight">Per-mode weight w (1 for the lowest symmetric mode).</param>
        /// <param name="halfWidth">Half the container's width along the axis, ℓ (m).</param>
        /// <param name="wavenumber">Mode wavenumber k (1/m).</param>
        /// <param name="depth">Liquid depth h (m).</param>
        /// <param name="upwardAcceleration">The container's upward acceleration (m/s²).</param>
        public static float VerticalResponseForcing(float response, float weight, float halfWidth, float wavenumber,
            float depth, float upwardAcceleration)
        {
            return response * weight * halfWidth * wavenumber * Tanh(wavenumber * depth) * upwardAcceleration;
        }

        /// <summary>
        /// Weight of box symmetric mode <paramref name="index"/> in the vertical response: (2/m)², the same
        /// 1/wavenumber² fall-off as the horizontal forcing (1 for m = 2, ¼ for m = 4).
        /// </summary>
        public static float EvenModeResponseWeight(int index)
        {
            float ratio = 2f / EvenModeNumber(index);
            return ratio * ratio;
        }

        /// <summary>
        /// Weight of axisymmetric cylinder mode <paramref name="index"/> in the vertical response: (λ₁/λₙ)²
        /// (1 for the first mode, about 0.30 for the second).
        /// </summary>
        public static float CylinderAxisymmetricResponseWeight(int index)
        {
            float ratio = CylinderAxisymmetricRoot(0) / CylinderAxisymmetricRoot(index);
            return ratio * ratio;
        }

        /// <summary>
        /// Advances liquid that may lift off the container floor by one step and returns the impact speed (m/s) if
        /// it landed during the step, else 0.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Relative to the container the liquid accelerates by −(g + a_up) along world up. While the container's
        /// upward acceleration is above −g that is downward and the floor holds the liquid in place. Once the
        /// container is pulled down faster than gravity (a_up &lt; −g: a quick downward flick, or the top of a
        /// toss), the liquid floats up off the floor in free flight, and falls back when the container slows down.
        /// </para>
        /// <para>
        /// The liquid is treated as a slug that moves as one, with an inelastic landing (no bounce; the impact goes
        /// into a splash instead, see <see cref="LandingSplashRate"/>) and an inelastic stop when the gap reaches
        /// <paramref name="maxGap"/> (the liquid pressed against the top). Semi-implicit Euler, like the modes.
        /// </para>
        /// </remarks>
        /// <param name="state">Gap and its rate; updated in place.</param>
        /// <param name="upwardAcceleration">The container's upward acceleration a_up (m/s²).</param>
        /// <param name="maxGap">Largest possible gap: all the air below the liquid (m).</param>
        /// <param name="deltaTime">Step length (s).</param>
        public static float StepLiftOff(ref LiftOffState state, float upwardAcceleration, float maxGap, float deltaTime)
        {
            float relativeAcceleration = -(Gravity + upwardAcceleration);
            if (state.Gap <= 0f && relativeAcceleration <= 0f)
            {
                // Resting on the floor and pressed onto it.
                state.Gap = 0f;
                state.Velocity = 0f;
                return 0f;
            }

            state.Velocity += relativeAcceleration * deltaTime;
            state.Gap += state.Velocity * deltaTime;
            if (state.Gap <= 0f)
            {
                float impactSpeed = Mathf.Max(-state.Velocity, 0f);
                state.Gap = 0f;
                state.Velocity = 0f;
                return impactSpeed;
            }

            if (state.Gap >= maxGap)
            {
                state.Gap = Mathf.Max(maxGap, 0f);
                state.Velocity = Mathf.Min(state.Velocity, 0f);
            }

            return 0f;
        }

        /// <summary>
        /// Change in rate (m/s) given to the lowest symmetric mode when floating liquid lands at
        /// <paramref name="impactSpeed"/>: −s·v. Negative, so the centre jumps up and the edges dip, like the jet
        /// thrown up when a bottle is slammed down.
        /// </summary>
        /// <param name="splash">Strength s (dimensionless).</param>
        /// <param name="impactSpeed">Landing speed relative to the container (m/s, ≥ 0).</param>
        public static float LandingSplashRate(float splash, float impactSpeed)
        {
            return -splash * Mathf.Max(impactSpeed, 0f);
        }

        /// <summary>
        /// Bessel function of the first kind of order zero, J₀(x), by the approximations of Press et al., Numerical
        /// Recipes (bessj0); absolute error about 1e-8. The liquid shaders use the same formula.
        /// </summary>
        public static float BesselJ0(float x)
        {
            double ax = System.Math.Abs((double)x);
            if (ax < 8.0)
            {
                double y = (double)x * x;
                double a1 = 57568490574.0 + y * (-13362590354.0 + y * (651619640.7 + y * (-11214424.18 +
                    y * (77392.33017 + y * -184.9052456))));
                double a2 = 57568490411.0 + y * (1029532985.0 + y * (9494680.718 + y * (59272.64853 +
                    y * (267.8532712 + y))));
                return (float)(a1 / a2);
            }

            double z = 8.0 / ax;
            double zz = z * z;
            double xx = ax - 0.785398164;
            double p = 1.0 + zz * (-0.1098628627e-2 + zz * (0.2734510407e-4 + zz * (-0.2073370639e-5 +
                zz * 0.2093887211e-6)));
            double q = -0.1562499995e-1 + zz * (0.1430488765e-3 + zz * (-0.6911147651e-5 + zz * (0.7621095161e-6 -
                zz * 0.934935152e-7)));
            return (float)(System.Math.Sqrt(0.636619772 / ax) * (System.Math.Cos(xx) * p - z * System.Math.Sin(xx) * q));
        }

        /// <summary>Wavenumber kₙ = ξₙ/R (1/m) of cylinder mode n in a cylinder of radius R.</summary>
        public static float CylinderModeWavenumber(float radius, int index)
        {
            return CylinderModeRoot(index) / Mathf.Max(radius, 1e-4f);
        }

        /// <summary>
        /// Normalised shape of cylinder mode n along one horizontal axis, at container coordinates (a, b) with a
        /// along that axis: ψₙ = J₁(kₙr)/J₁(ξₙ) · a/r, r = √(a² + b²) clamped to R. ±1 at the wall on the axis.
        /// </summary>
        /// <remarks>
        /// The first antisymmetric modes of an upright cylinder are J₁(ξₙ r/R)·cosθ (Dodge 2000); along the other
        /// horizontal axis the same function with sinθ, i.e. with the coordinates swapped.
        /// </remarks>
        public static float CylinderModeShape(float radius, int index, float along, float across)
        {
            float r = Mathf.Sqrt(along * along + across * across);
            if (r < 1e-6f)
            {
                return 0f;
            }

            float clampedR = Mathf.Min(r, Mathf.Max(radius, 1e-4f));
            float k = CylinderModeWavenumber(radius, index);
            return BesselJ1(k * clampedR) / CylinderModeWallValue(index) * (along / r);
        }

        /// <summary>
        /// Largest |ψₙ| anywhere in the cylinder: 1 for the first mode, more for higher modes whose inner crests
        /// (|J₁| ≤ 0.58187) are taller than their wall value.
        /// </summary>
        public static float CylinderModeShapeMaximum(int index)
        {
            return Mathf.Max(1f, BesselJ1Maximum / Mathf.Abs(CylinderModeWallValue(index)));
        }

        /// <summary>
        /// Forcing coefficient Qₙ of cylinder mode n (β̈ + 2ζωβ̇ + ω²β = Qₙ·a): −kₙ tanh(kₙh)·xₙ, where the
        /// projection of x onto ψₙ is xₙ = 2R/(ξₙ² − 1) (from ∫r²J₁(kr)dr = r²J₂(kr)/k and J₂(ξₙ) = J₁(ξₙ)/ξₙ at roots
        /// of J₁′). Dimensionless: Qₙ = −2ξₙ tanh(kₙh)/(ξₙ² − 1).
        /// </summary>
        public static float CylinderModeForcingCoefficient(float radius, int index, float depth)
        {
            float xi = CylinderModeRoot(index);
            float k = CylinderModeWavenumber(radius, index);
            return -2f * xi * Tanh(k * Mathf.Max(depth, MinimumDepth)) / (xi * xi - 1f);
        }

        /// <summary>
        /// Contribution of a unit amplitude of cylinder mode n to the least-squares mean slope along its axis:
        /// ∬x·ψₙ dA / ∬x² dA = (πR³/ξₙ²)/(πR⁴/4) = 4/(ξₙ² R).
        /// </summary>
        public static float CylinderModeMeanSlopeFactor(float radius, int index)
        {
            float xi = CylinderModeRoot(index);
            return 4f / (xi * xi * Mathf.Max(radius, 1e-4f));
        }

        /// <summary>
        /// Bessel function of the first kind of order one, J₁(x), by the rational and asymptotic approximations of
        /// Press et al., Numerical Recipes (bessj1); absolute error about 1e-8. The liquid shaders use the same
        /// formula.
        /// </summary>
        public static float BesselJ1(float x)
        {
            double ax = System.Math.Abs((double)x);
            if (ax < 8.0)
            {
                double y = (double)x * x;
                double a1 = x * (72362614232.0 + y * (-7895059235.0 + y * (242396853.1 + y * (-2972611.439 +
                    y * (15704.48260 + y * -30.16036606)))));
                double a2 = 144725228442.0 + y * (2300535178.0 + y * (18583304.74 + y * (99447.43394 +
                    y * (376.9991397 + y))));
                return (float)(a1 / a2);
            }

            double z = 8.0 / ax;
            double zz = z * z;
            double xx = ax - 2.356194491;
            double p = 1.0 + zz * (0.183105e-2 + zz * (-0.3516396496e-4 + zz * (0.2457520174e-5 + zz * -0.240337019e-6)));
            double q = 0.04687499995 + zz * (-0.2002690873e-3 + zz * (0.8449199096e-5 + zz * (-0.88228987e-6 +
                zz * 0.105787412e-6)));
            double answer = System.Math.Sqrt(0.636619772 / ax) * (System.Math.Cos(xx) * p - z * System.Math.Sin(xx) * q);
            return (float)(x < 0f ? -answer : answer);
        }

        /// <summary>
        /// Envelope amplitude of an oscillating mode: √(β² + (β̇/ω)²). For β = A·cos(ωt) this equals A at every
        /// instant, so it measures how big the motion is without flickering through zero each swing.
        /// </summary>
        public static float ModeEnvelope(SloshModeState state, float naturalFrequency)
        {
            float rateTerm = state.Rate / Mathf.Max(naturalFrequency, 1e-3f);
            return Mathf.Sqrt(state.Amplitude * state.Amplitude + rateTerm * rateTerm);
        }

        /// <summary>
        /// Viscous damping ratio of mode n along one axis of a rectangular tank, from the laminar boundary layer on
        /// the wetted walls and bottom (Keulegan 1959, as given by Faltinsen &amp; Timokha 2009).
        /// </summary>
        /// <remarks>
        /// <para>  ζₙ = √(ν / (2 w² ωₙ)) · [ w/b + 1 + 2πn(½ − h/w) / sinh(2πnh/w) ]</para>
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
        /// <param name="naturalFrequency">ωₙ of the mode (rad/s).</param>
        /// <param name="modeNumber">n (1 for the first mode).</param>
        public static float RectangularViscousDamping(float kinematicViscosity, float length, float breadth,
            float depth, float naturalFrequency, int modeNumber = 1)
        {
            float nu = Mathf.Max(kinematicViscosity, 0f);
            float w = Mathf.Max(length, 1e-4f);
            float b = Mathf.Max(breadth, 1e-4f);
            float h = Mathf.Max(depth, MinimumDepth);
            float omega = Mathf.Max(naturalFrequency, 1e-3f);
            float n = Mathf.Max(modeNumber, 1);
            float bottom = 2f * Mathf.PI * n * (0.5f - h / w) / Sinh(2f * Mathf.PI * n * h / w);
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
        /// §348). Negligible for water in large tanks; it matters for viscous liquids in small containers and for
        /// short (high-mode) waves.
        /// </remarks>
        public static float BulkViscousDamping(float kinematicViscosity, float wavenumber, float naturalFrequency)
        {
            return 2f * Mathf.Max(kinematicViscosity, 0f) * wavenumber * wavenumber /
                   Mathf.Max(naturalFrequency, 1e-3f);
        }

        /// <summary>
        /// Extra damping ratio from large-amplitude effects (steep run-up at the walls, wave breaking, splashing):
        /// ζ = c · η_wall / L, the wave height at the wall relative to the tank length.
        /// </summary>
        /// <remarks>
        /// Linear viscous theory holds only for small waves; experiments find damping rising with amplitude as the
        /// motion becomes steep and breaks (Dodge 2000: noticeably nonlinear above a wall amplitude of about 10 % of
        /// the tank size; Bäuerlein &amp; Avila 2021). Modelling that rise as proportional to amplitude follows the
        /// amplitude-dependent damping used in equivalent mechanical models of sloshing tanks. The coefficient c
        /// has no universal value: it is a tuning parameter, see the write-up.
        /// </remarks>
        /// <param name="coefficient">c (dimensionless).</param>
        /// <param name="relativeWallHeight">Envelope wave height at the wall divided by the tank length.</param>
        public static float AmplitudeDamping(float coefficient, float relativeWallHeight)
        {
            return Mathf.Max(coefficient, 0f) * Mathf.Abs(relativeWallHeight);
        }

        /// <summary>
        /// Soft limit: limit · tanh(value / limit). Linear for small values, approaching but never reaching ±limit.
        /// </summary>
        public static float SoftClampSlope(float value, float limit)
        {
            float l = Mathf.Max(limit, 1e-4f);
            return l * Tanh(value / l);
        }

        /// <summary>
        /// Factor in (0, 1] by which to scale a non-negative quantity so that it is soft-limited to
        /// <paramref name="limit"/> (see <see cref="SoftClampSlope"/>). 1 for zero.
        /// </summary>
        public static float SoftLimitScale(float value, float limit)
        {
            return value > 1e-9f ? SoftClampSlope(value, limit) / value : 1f;
        }

        /// <summary>
        /// Number of equal sub-steps needed to advance <paramref name="deltaTime"/> with steps no longer than
        /// min(<see cref="MaximumSubstep"/>, 0.1/ω).
        /// </summary>
        /// <remarks>
        /// 0.1/ω keeps about 60 steps per oscillation period, so the integrator stays accurate for fast modes
        /// (a cup sloshes at ω ≈ 21 rad/s, a box tank's 7th mode at ≈ 14 rad/s).
        /// </remarks>
        public static int SubstepCount(float deltaTime, float naturalFrequency)
        {
            float maxStep = Mathf.Min(MaximumSubstep, 0.1f / Mathf.Max(naturalFrequency, 1e-3f));
            return Mathf.Max(1, Mathf.CeilToInt(deltaTime / maxStep));
        }

        /// <summary>
        /// Advances one mode by <paramref name="deltaTime"/> with the forcing held constant:
        /// β̈ = F − 2ζω β̇ − ω² β.
        /// </summary>
        /// <remarks>
        /// Semi-implicit (symplectic) Euler: the rate is updated first and the new rate moves the amplitude. It is
        /// stable for ωh &lt; 2 and accurate at the ωh ≤ 0.1 used here, and sub-stepping by time (not by frame)
        /// makes the result independent of the frame rate.
        /// </remarks>
        /// <param name="state">Mode state, updated in place.</param>
        /// <param name="naturalFrequency">ω (rad/s).</param>
        /// <param name="dampingRatio">ζ (dimensionless).</param>
        /// <param name="forcing">F, the right-hand side (e.g. Qₘ·a), in amplitude units per s².</param>
        /// <param name="deltaTime">Time to advance (s). Non-positive values do nothing.</param>
        public static void StepMode(ref SloshModeState state, float naturalFrequency, float dampingRatio,
            float forcing, float deltaTime)
        {
            if (!(deltaTime > 0f))
            {
                return;
            }

            int substeps = SubstepCount(deltaTime, naturalFrequency);
            float h = deltaTime / substeps;
            float omegaSquared = naturalFrequency * naturalFrequency;
            float damping = 2f * dampingRatio * naturalFrequency;

            float amplitude = state.Amplitude;
            float rate = state.Rate;
            for (int i = 0; i < substeps; i++)
            {
                float acceleration = forcing - damping * rate - omegaSquared * amplitude;
                rate += acceleration * h;
                amplitude += rate * h;
            }

            state.Amplitude = amplitude;
            state.Rate = rate;
        }

        /// <summary>
        /// Heuristic extra driving acceleration from angular acceleration about the OTHER horizontal axis.
        /// </summary>
        /// <remarks>
        /// HEURISTIC, tunable. When a tank rotates, its walls at the height of the liquid's free surface move
        /// tangentially relative to the measured liquid centre. Treating the liquid at half its depth (h/2) as
        /// a point at that lever arm, rotation with angular acceleration α contributes a tangential acceleration
        /// of magnitude (h/2)·α. The coupling factor scales it (0 disables it). This is not part of the linear
        /// modal theory; see the write-up's limitations section.
        /// </remarks>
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
