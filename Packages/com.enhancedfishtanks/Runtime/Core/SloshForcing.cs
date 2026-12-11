using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// How the container's motion drives the modes beyond plain horizontal acceleration: gravity changed by vertical
    /// acceleration, the tiny seed that starts Faraday waves, the walls dragging the edges up and down, and a
    /// heuristic push from rotation. Background: Documentation~/Physics.md §4.
    /// </summary>
    public static class SloshForcing
    {
        /// <summary>Lowest effective gravity allowed, as a fraction of g.</summary>
        public const float MinimumGravityFraction = 0.2f;

        /// <summary>Highest effective gravity allowed, as a multiple of g.</summary>
        public const float MaximumGravityFactor = 3f;

        /// <summary>
        /// Gravity felt by liquid in a container accelerating vertically: g + a_up, clamped to [0.2 g, 3 g].
        /// Every mode's ω² scales with it, which is what makes vertical shaking grow Faraday waves.
        /// </summary>
        /// <param name="upwardAcceleration">The container's acceleration along world up (m/s²).</param>
        public static float EffectiveGravity(float upwardAcceleration)
        {
            return Mathf.Clamp(SloshMath.Gravity + upwardAcceleration, MinimumGravityFraction * SloshMath.Gravity,
                MaximumGravityFactor * SloshMath.Gravity);
        }

        /// <summary>
        /// The small seed vertical acceleration leaks into every mode, ε·a_up with alternating sign (imperfection
        /// model). A still container receives nothing.
        /// </summary>
        /// <param name="coupling">ε (about 10⁻³).</param>
        /// <param name="upwardAcceleration">The container's upward acceleration (m/s²).</param>
        /// <param name="modeIndex">Alternates the sign so neighbouring modes are seeded differently.</param>
        public static float Imperfection(float coupling, float upwardAcceleration, int modeIndex)
        {
            float sign = modeIndex % 2 == 0 ? 1f : -1f;
            return coupling * upwardAcceleration * sign;
        }

        /// <summary>
        /// Forcing (m/s²) of a symmetric mode by vertical acceleration, c·w·ℓ·k·tanh(kh)·a_up: the edges climb when
        /// the container is lifted (phenomenological). A steady a_up holds the mode at β = c·w·ℓ·a_up/g_eff.
        /// </summary>
        /// <param name="response">Strength c (0 = ideal-fluid theory).</param>
        /// <param name="weight">Per-mode weight w (1 for the lowest symmetric mode).</param>
        /// <param name="halfWidth">Half the container's width along the axis, ℓ (m).</param>
        /// <param name="wavenumber">k (1/m).</param>
        /// <param name="depth">h (m).</param>
        /// <param name="upwardAcceleration">The container's upward acceleration (m/s²).</param>
        public static float VerticalResponse(float response, float weight, float halfWidth, float wavenumber,
            float depth, float upwardAcceleration)
        {
            return response * weight * halfWidth * wavenumber * SloshMath.Tanh(wavenumber * depth) *
                   upwardAcceleration;
        }

        /// <summary>
        /// Heuristic extra acceleration (h/2)·α·coupling from angular acceleration α about the other horizontal
        /// axis. Not part of the linear theory.
        /// </summary>
        public static float RotationCoupling(float coupling, float depth, float angularAcceleration)
        {
            return coupling * 0.5f * Mathf.Max(depth, 0f) * angularAcceleration;
        }
    }
}
