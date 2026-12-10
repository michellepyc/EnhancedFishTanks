using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Pure math for the liquid's cosmetic surface effects: how agitated the tank is on a 0–1 scale, the small
    /// wind-ripple-like waves drawn on top of the sloshing surface, and how much foam the liquid carries.
    /// </summary>
    /// <remarks>
    /// <para>
    /// COSMETIC. None of this feeds back into the slosh model or <see cref="IWaterSurface.SurfacePlane"/>; it only
    /// decides what the shaders draw. The physics is used to make the cosmetics behave plausibly: ripples travel at
    /// the speed of real capillary-gravity waves of their length, and a viscous liquid smooths them out.
    /// </para>
    /// <para>
    /// Ripples: three short waves (wavelengths 2.6, 1.7 and 1.1 cm) travelling in fixed directions in the container's
    /// own frame. Their frequency follows the capillary-gravity dispersion relation ω² = g·k + (γ/ρ)·k³ (deep water;
    /// γ/ρ ≈ 7.3e-5 m³/s² for water), and their amplitude is set from a steepness s = a·k, kept small so the
    /// surface's normal tilts by only a few degrees (visible as moving glints, sub-millimetre in height). Viscosity
    /// damps a wave of wavenumber k at the rate 2νk² (Lamb, Hydrodynamics, §348); comparing that with ω gives a
    /// factor ω / (ω + 2νk²): about 1 for water, much smaller for honey.
    /// </para>
    /// <para>
    /// Foam: an amount from 0 to 1. A liquid keeps its preset's resting foam (a soda's head, water's thin meniscus
    /// line); shaking whips up more once agitation passes a threshold, and a landing after lift-off adds a burst
    /// that grows with the impact speed. The renderer smooths the amount with a fast attack and the preset's
    /// foam lifetime as release.
    /// </para>
    /// </remarks>
    public static class LiquidEffectsMath
    {
        /// <summary>Number of ripple waves drawn on the surface.</summary>
        public const int RippleCount = 3;

        /// <summary>Surface tension over density of water, γ/ρ (m³/s²): 0.072 N/m / 1000 kg/m³ ≈ 7.3e-5.</summary>
        public const float WaterSurfaceTensionPerDensity = 7.3e-5f;

        /// <summary>Steepness a·k of each ripple at full strength: small, so ripples tilt the surface by ≤ ~7°.</summary>
        public const float RippleSteepness = 0.04f;

        /// <summary>Ripple level at rest (fraction of full strength): a faint shimmer, so a still surface is not dead.</summary>
        public const float IdleRippleLevel = 0.1f;

        /// <summary>Agitation level below which shaking adds no foam (gentle handling only ripples the surface).</summary>
        public const float FoamAgitationThreshold = 0.15f;

        /// <summary>Landing speed (m/s) whose splash adds a full foam burst.</summary>
        public const float FullFoamLandingSpeed = 1.5f;

        /// <summary>
        /// Speed (m/s) at which the surface must run up a wall before it throws spray. Real wall run-up sheds droplets
        /// once the rising sheet is fast enough to detach; about a third of a metre per second is used here.
        /// </summary>
        public const float SprayRiseSpeed = 0.35f;

        /// <summary>Kinematic viscosity (m²/s) at which the spray is halved: viscous liquids hold together.</summary>
        public const float SprayHalfViscosity = 2e-5f;

        /// <summary>Width (m) of the foam band at the walls with no foam: the meniscus line.</summary>
        public const float MeniscusWidth = 0.0015f;

        /// <summary>Extra width (m) of the foam band at the walls per unit of foam amount.</summary>
        public const float FoamBandWidthPerAmount = 0.02f;

        /// <summary>
        /// Agitation on a 0–1 scale: 1 − exp(−a/g), with a the tank's agitation (m/s², see
        /// <see cref="ITankMotionSource.Agitation"/>). 0 at rest, about 0.63 at one g of shaking, saturating
        /// towards 1.
        /// </summary>
        public static float AgitationLevel(float agitation)
        {
            return 1f - Mathf.Exp(-Mathf.Max(agitation, 0f) / SloshMath.Gravity);
        }

        /// <summary>
        /// Foam amount the liquid tends towards (0–1): the resting foam plus what shaking whips up above
        /// <see cref="FoamAgitationThreshold"/> (linear up to a full amount at agitation level 1).
        /// </summary>
        /// <param name="restFoam">The preset's resting foam (0–1).</param>
        /// <param name="agitationLevel">See <see cref="AgitationLevel"/> (0–1).</param>
        public static float FoamTarget(float restFoam, float agitationLevel)
        {
            float whipped = Mathf.Max(agitationLevel - FoamAgitationThreshold, 0f) / (1f - FoamAgitationThreshold);
            return Mathf.Clamp01(Mathf.Clamp01(restFoam) + whipped);
        }

        /// <summary>Foam burst (0–1) from liquid landing at <paramref name="impactSpeed"/> (m/s): v / 1.5 m/s, clamped.</summary>
        public static float LandingFoam(float impactSpeed)
        {
            return Mathf.Clamp01(impactSpeed / FullFoamLandingSpeed);
        }

        /// <summary>
        /// Width (m) of the foam band along the walls: the meniscus line plus 2 cm per unit of foam, at most a third
        /// of the container's half width so foam never covers a small cup completely by this band alone.
        /// </summary>
        public static float FoamBandWidth(float amount, float halfWidth)
        {
            float width = MeniscusWidth + FoamBandWidthPerAmount * Mathf.Clamp01(amount);
            return Mathf.Min(width, Mathf.Max(halfWidth, 0f) / 3f);
        }

        /// <summary>
        /// How readily a liquid breaks into droplets (0–1): 1 / (1 + ν/ν½). Water ≈ 0.95, oil ≈ 0.2, honey ≈ 0.01 —
        /// the more viscous a liquid, the more it stays in one piece (a crude stand-in for the Ohnesorge number).
        /// </summary>
        public static float SplashViscosityFactor(float kinematicViscosity)
        {
            return 1f / (1f + Mathf.Max(kinematicViscosity, 0f) / SprayHalfViscosity);
        }

        /// <summary>
        /// Droplets per second thrown from one wall point whose surface rises at <paramref name="riseSpeed"/> (m/s):
        /// nothing below <see cref="SprayRiseSpeed"/>, then <paramref name="dropletsPerMetre"/> per m/s of excess,
        /// scaled by <see cref="SplashViscosityFactor"/>.
        /// </summary>
        public static float SprayRate(float riseSpeed, float dropletsPerMetre, float kinematicViscosity)
        {
            float excess = Mathf.Max(riseSpeed - SprayRiseSpeed, 0f);
            return excess * Mathf.Max(dropletsPerMetre, 0f) * SplashViscosityFactor(kinematicViscosity);
        }

        /// <summary>Wavelength (m) of ripple <paramref name="index"/>: 2.6, 1.7 and 1.1 cm.</summary>
        public static float RippleWavelength(int index)
        {
            return index == 0 ? 0.026f : index == 1 ? 0.017f : 0.011f;
        }

        /// <summary>Wavenumber k = 2π/λ (rad/m) of ripple <paramref name="index"/>.</summary>
        public static float RippleWavenumber(int index)
        {
            return 2f * Mathf.PI / RippleWavelength(index);
        }

        /// <summary>
        /// Angular frequency (rad/s) of a deep-water capillary-gravity wave: ω = √(g·k + (γ/ρ)·k³), water's γ/ρ.
        /// </summary>
        public static float CapillaryGravityFrequency(float wavenumber)
        {
            float k = Mathf.Max(wavenumber, 0f);
            return Mathf.Sqrt(SloshMath.Gravity * k + WaterSurfaceTensionPerDensity * k * k * k);
        }

        /// <summary>
        /// How much of a ripple survives the liquid's viscosity: ω / (ω + 2νk²). About 1 for water, about 0.8 for
        /// oil and below 0.2 for honey at the shortest ripple.
        /// </summary>
        /// <param name="kinematicViscosity">ν (m²/s).</param>
        /// <param name="wavenumber">k (rad/m).</param>
        public static float ViscousRippleFactor(float kinematicViscosity, float wavenumber)
        {
            float omega = CapillaryGravityFrequency(wavenumber);
            float decay = 2f * Mathf.Max(kinematicViscosity, 0f) * wavenumber * wavenumber;
            return omega / Mathf.Max(omega + decay, 1e-6f);
        }

        /// <summary>Amplitude (m) of a wave with steepness s = a·k: a = s / k.</summary>
        public static float RippleAmplitude(float steepness, float wavenumber)
        {
            return steepness / Mathf.Max(wavenumber, 1e-3f);
        }

        /// <summary>
        /// Amplitudes (m) of the three ripples for a given strength, agitation level and viscosity:
        /// strength · (idle + (1 − idle)·level) · (s/k) · viscous factor, per ripple.
        /// </summary>
        /// <param name="strength">The liquid preset's ripple strength (0–1).</param>
        /// <param name="agitationLevel">See <see cref="AgitationLevel"/> (0–1).</param>
        /// <param name="kinematicViscosity">ν (m²/s).</param>
        public static Vector3 RippleAmplitudes(float strength, float agitationLevel, float kinematicViscosity)
        {
            float level = Mathf.Clamp01(strength) *
                          (IdleRippleLevel + (1f - IdleRippleLevel) * Mathf.Clamp01(agitationLevel));
            Vector3 amplitudes = Vector3.zero;
            for (int i = 0; i < RippleCount; i++)
            {
                float k = RippleWavenumber(i);
                amplitudes[i] = level * RippleAmplitude(RippleSteepness, k) * ViscousRippleFactor(kinematicViscosity, k);
            }

            return amplitudes;
        }
    }
}
