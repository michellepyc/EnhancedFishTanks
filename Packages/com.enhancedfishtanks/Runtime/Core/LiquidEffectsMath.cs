using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// The liquid's cosmetic effects: how agitated the tank is (0–1), small ripples on top of the slosh, how much
    /// foam the liquid carries, and the colour of a thin poured stream. Cosmetic only: none of it feeds back into
    /// the slosh or <see cref="IWaterSurface.SurfacePlane"/>. Background: Documentation~/Physics.md §11.
    /// </summary>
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

        /// <summary>Width (m) of the foam band at the walls with no foam: the meniscus line.</summary>
        public const float MeniscusWidth = 0.0015f;

        /// <summary>
        /// Least opacity of a thin stream of liquid: even a clear one is seen by the light it reflects and bends.
        /// </summary>
        public const float MinimumStreamOpacity = 0.3f;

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

        /// <summary>
        /// Colour of a layer of liquid <paramref name="thickness"/> metres thick (a poured stream): opacity is the
        /// mean of 1 − exp(−σ_c·d), at least <see cref="MinimumStreamOpacity"/>; each channel darkens by its
        /// transmittance; clear layers turn whiter. Water gives a pale glint, cola dark brown.
        /// </summary>
        /// <param name="body">The preset's body colour (rgb) and maximum opacity (a).</param>
        /// <param name="absorption">σ (1/m).</param>
        /// <param name="perChannel">Per-channel multipliers of σ.</param>
        /// <param name="darkening">How much thick paths darken (0–1), as in the body shader.</param>
        /// <param name="thickness">Layer thickness d (m).</param>
        public static Color ThinLayerColor(Color body, float absorption, Vector3 perChannel, float darkening,
            float thickness)
        {
            float sigmaD = Mathf.Max(absorption, 0f) * Mathf.Max(thickness, 0f);
            float tr = Mathf.Exp(-sigmaD * perChannel.x);
            float tg = Mathf.Exp(-sigmaD * perChannel.y);
            float tb = Mathf.Exp(-sigmaD * perChannel.z);
            float opacity = (3f - tr - tg - tb) / 3f * body.a;
            float alpha = Mathf.Clamp(opacity, MinimumStreamOpacity, Mathf.Max(body.a, MinimumStreamOpacity));
            float k = Mathf.Clamp01(darkening);
            var tinted = new Color(body.r * Mathf.Lerp(1f, tr, k), body.g * Mathf.Lerp(1f, tg, k),
                body.b * Mathf.Lerp(1f, tb, k), 1f);
            // Reflected light only shows where little comes through the layer itself.
            float clear = 1f - alpha;
            Color color = Color.Lerp(tinted, Color.white, 0.6f * clear * clear);
            color.a = alpha;
            return color;
        }
    }
}
