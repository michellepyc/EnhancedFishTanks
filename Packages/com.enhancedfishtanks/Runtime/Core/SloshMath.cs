using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Constants and helpers shared by the slosh model. The model itself is split by topic: <see cref="BoxModes"/>,
    /// <see cref="CylinderModes"/>, <see cref="SloshDamping"/> and <see cref="SloshIntegrator"/>.
    /// Derivations: Documentation~/Physics.md §1.
    /// </summary>
    public static class SloshMath
    {
        /// <summary>Standard gravity, m/s².</summary>
        public const float Gravity = 9.81f;

        /// <summary>Kinematic viscosity of water at about 20 °C, m²/s.</summary>
        public const float WaterKinematicViscosity = 1.0e-6f;

        /// <summary>Shallowest fill depth used in the frequency formulas (m); below it they degenerate to zero.</summary>
        public const float MinimumDepth = 0.005f;

        /// <summary>
        /// Largest damping ratio a mode is given. Thick honey's first mode in a bottle reaches about 30 (it creeps back
        /// over seconds instead of swinging); the cap only stops runaway values for its shortest modes.
        /// </summary>
        public const float MaximumDampingRatio = 100f;

        /// <summary>
        /// Antisymmetric modes simulated per horizontal axis (box: m = 1, 3, 5, 7). Four capture 99.99 % of the
        /// quasi-static tilt and fit in one float4 shader property.
        /// </summary>
        public const int ModesPerAxis = 4;

        /// <summary>
        /// Natural angular frequency (rad/s) of a mode with wavenumber k in liquid of depth h: ω² = g·k·tanh(kh).
        /// </summary>
        /// <param name="gravity">Effective gravity (m/s²).</param>
        /// <param name="wavenumber">k (1/m).</param>
        /// <param name="depth">h (m); clamped to at least <see cref="MinimumDepth"/>.</param>
        public static float ModeFrequency(float gravity, float wavenumber, float depth)
        {
            float h = Mathf.Max(depth, MinimumDepth);
            return Mathf.Sqrt(Mathf.Max(gravity, 0f) * wavenumber * Tanh(wavenumber * h));
        }

        /// <summary>
        /// Envelope of an oscillating mode, √(β² + (β̇/ω)²): its size without flickering through zero each swing.
        /// </summary>
        public static float ModeEnvelope(SloshModeState state, float naturalFrequency)
        {
            float rateTerm = state.Rate / Mathf.Max(naturalFrequency, 1e-3f);
            return Mathf.Sqrt(state.Amplitude * state.Amplitude + rateTerm * rateTerm);
        }

        /// <summary>
        /// Heuristic extra acceleration (h/2)·α·coupling from angular acceleration α about the other horizontal
        /// axis. Not part of the linear theory (Documentation~/Physics.md §4).
        /// </summary>
        public static float RotationCoupling(float coupling, float depth, float angularAcceleration)
        {
            return coupling * 0.5f * Mathf.Max(depth, 0f) * angularAcceleration;
        }

        /// <summary>Soft limit: limit · tanh(value / limit). Linear for small values, never reaching ±limit.</summary>
        public static float SoftClampSlope(float value, float limit)
        {
            float l = Mathf.Max(limit, 1e-4f);
            return l * Tanh(value / l);
        }

        /// <summary>Factor in (0, 1] that soft-limits a non-negative value to <paramref name="limit"/>; 1 for zero.</summary>
        public static float SoftLimitScale(float value, float limit)
        {
            return value > 1e-9f ? SoftClampSlope(value, limit) / value : 1f;
        }

        /// <summary>Hyperbolic sine, saturating beyond |x| = 40 to stay finite.</summary>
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

        /// <summary>Hyperbolic tangent, saturating beyond |x| = 20 to stay finite.</summary>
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
