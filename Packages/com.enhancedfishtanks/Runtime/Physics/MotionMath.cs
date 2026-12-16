// Signals from the tank's motion: MotionMath turns Transform poses into smooth velocity and acceleration, and
// LiquidEffectsMath turns them into the cosmetic effects (agitation, ripples, foam, stream colour).

using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Turning a sequence of Transform poses into smooth motion signals (used by <c>TankMotionState</c>).
    /// Background: Physics.md §8.
    /// </summary>
    public static class MotionMath
    {
        /// <summary>
        /// Below this value of sin(θ/2) a frame-to-frame rotation is treated as no rotation at all, because its
        /// axis is numerically meaningless there. 1e-7 corresponds to θ ≈ 1.1e-5°, far below anything visible.
        /// </summary>
        public const float MinimumHalfAngleSine = 1e-7f;

        /// <summary>
        /// Angular velocity (world axis × rate, rad/s) that rotates <paramref name="previous"/> into
        /// <paramref name="current"/> over <paramref name="deltaTime"/> seconds, taking the shortest way round.
        /// </summary>
        /// <param name="previous">World rotation at the previous sample.</param>
        /// <param name="current">World rotation at the current sample.</param>
        /// <param name="deltaTime">Time between the samples, in seconds. Non-positive values return zero.</param>
        /// <returns>Angular velocity in rad/s; zero for no rotation or an invalid time step.</returns>
        public static Vector3 AngularVelocityFromRotations(Quaternion previous, Quaternion current, float deltaTime)
        {
            if (!(deltaTime > 0f))
            {
                // Paused or first frame: no meaningful rate exists. The negated test also rejects NaN.
                return Vector3.zero;
            }

            // World-space delta rotation: current = delta · previous  =>  delta = current · previous⁻¹.
            // Normalize both inputs first so float drift in |q| cannot distort the angle.
            Quaternion delta = Normalize(current) * Quaternion.Inverse(Normalize(previous));

            // q and −q describe the same rotation; the one with w ≥ 0 has angle θ ∈ [0°, 180°], i.e. the short way
            // round (a 350° → 10° step is +20°, not −340°). This is the same result as Quaternion.ToAngleAxis
            // followed by wrapping angles above 180° to angle − 360°.
            if (delta.w < 0f)
            {
                delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
            }

            // A unit quaternion is (axis · sin(θ/2), cos(θ/2)). ToAngleAxis recovers θ = 2·acos(w), which loses
            // all precision for small θ: at 90 °/s and 1000 fps, w = cos(0.045°) rounds to exactly 1 in single
            // precision and the rotation vanishes. θ = 2·atan2(sin(θ/2), cos(θ/2)) stays accurate at any angle.
            Vector3 axisTimesSine = new Vector3(delta.x, delta.y, delta.z);
            float halfAngleSine = axisTimesSine.magnitude;
            if (halfAngleSine < MinimumHalfAngleSine)
            {
                // Identity rotation: the axis is undefined. Report no rotation rather than a random direction.
                return Vector3.zero;
            }

            float angleRadians = 2f * Mathf.Atan2(halfAngleSine, delta.w);

            // ω = axis · θ / Δt (rad/s).
            return axisTimesSine / halfAngleSine * (angleRadians / deltaTime);
        }

        /// <summary>
        /// Blend factor for a first-order low-pass filter, <c>y += α (x − y)</c>, that behaves the same at any
        /// frame rate.
        /// </summary>
        /// <remarks>α = 1 − exp(−Δt/τ), so two short steps equal one long step.</remarks>
        /// <param name="deltaTime">Step length in seconds. Non-positive values return 0 (no change).</param>
        /// <param name="timeConstant">Time constant τ in seconds. Non-positive values return 1 (no smoothing).</param>
        /// <returns>α in [0, 1].</returns>
        public static float LowPassAlpha(float deltaTime, float timeConstant)
        {
            if (!(deltaTime > 0f))
            {
                return 0f;
            }

            if (!(timeConstant > 0f))
            {
                return 1f;
            }

            return 1f - Mathf.Exp(-deltaTime / timeConstant);
        }

        /// <summary>
        /// One step of an attack/release envelope follower: it moves towards a rising input with time constant
        /// <paramref name="attackTimeConstant"/> and towards a falling input with the (usually longer)
        /// <paramref name="releaseTimeConstant"/>.
        /// </summary>
        /// <remarks>A peak follower: reacts to a shake within frames, then decays slowly instead of flickering.</remarks>
        /// <param name="current">The envelope value after the previous step.</param>
        /// <param name="input">The raw signal this step.</param>
        /// <param name="deltaTime">Step length in seconds.</param>
        /// <param name="attackTimeConstant">Time constant (s) used while the input is above the envelope.</param>
        /// <param name="releaseTimeConstant">Time constant (s) used while the input is below the envelope.</param>
        /// <returns>The new envelope value.</returns>
        public static float Envelope(float current, float input, float deltaTime, float attackTimeConstant,
            float releaseTimeConstant)
        {
            float timeConstant = input > current ? attackTimeConstant : releaseTimeConstant;
            return current + LowPassAlpha(deltaTime, timeConstant) * (input - current);
        }

        /// <summary>True when every component of <paramref name="v"/> is a finite number (not NaN or ±∞).</summary>
        public static bool IsFinite(Vector3 v)
        {
            return float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        }

        /// <summary>True when every component of <paramref name="v"/> is a finite number (not NaN or ±∞).</summary>
        public static bool IsFinite(Vector4 v)
        {
            return float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z) && float.IsFinite(v.w);
        }

        /// <summary>
        /// Unit-length copy of <paramref name="q"/>; identity if <paramref name="q"/> is zero or not finite.
        /// </summary>
        public static Quaternion Normalize(Quaternion q)
        {
            float lengthSquared = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (!(lengthSquared > 1e-12f) || !float.IsFinite(lengthSquared))
            {
                return Quaternion.identity;
            }

            float inverseLength = 1f / Mathf.Sqrt(lengthSquared);
            return new Quaternion(q.x * inverseLength, q.y * inverseLength, q.z * inverseLength, q.w * inverseLength);
        }
    }

    /// <summary>
    /// The liquid's cosmetic effects: how agitated the tank is (0–1), small ripples on top of the slosh, how much
    /// foam the liquid carries, and the colour of a thin poured stream. Cosmetic only: none of it feeds back into
    /// the slosh or <see cref="IWaterSurface.SurfacePlane"/>. Background: Physics.md §10.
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
