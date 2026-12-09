using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Pure math for the liquid's cosmetic surface effects: how agitated the tank is on a 0–1 scale, and the small
    /// wind-ripple-like waves drawn on top of the sloshing surface.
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

        /// <summary>
        /// Agitation on a 0–1 scale: 1 − exp(−a/g), with a the tank's agitation (m/s², see
        /// <see cref="ITankMotionSource.Agitation"/>). 0 at rest, about 0.63 at one g of shaking, saturating
        /// towards 1.
        /// </summary>
        public static float AgitationLevel(float agitation)
        {
            return 1f - Mathf.Exp(-Mathf.Max(agitation, 0f) / SloshMath.Gravity);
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
