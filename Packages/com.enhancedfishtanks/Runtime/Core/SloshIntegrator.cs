using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>State of one sloshing mode: its amplitude β (m) and the amplitude's rate of change (m/s).</summary>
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
    /// Steps one mode, a damped driven oscillator β̈ = F − 2ζωβ̇ − ω²β, with semi-implicit Euler (damping taken
    /// implicitly, so any ζ is stable) in sub-steps short enough to be accurate and frame-rate independent.
    /// Details: Documentation~/Physics.md §5.
    /// </summary>
    public static class SloshIntegrator
    {
        /// <summary>Longest integration sub-step, in seconds.</summary>
        public const float MaximumSubstep = 1f / 240f;

        /// <summary>Equal sub-steps needed to advance <paramref name="deltaTime"/> in steps ≤ min(1/240 s, 0.1/ω).</summary>
        public static int SubstepCount(float deltaTime, float naturalFrequency)
        {
            float maxStep = Mathf.Min(MaximumSubstep, 0.1f / Mathf.Max(naturalFrequency, 1e-3f));
            return Mathf.Max(1, Mathf.CeilToInt(deltaTime / maxStep));
        }

        /// <summary>Advances one mode by <paramref name="deltaTime"/> with the forcing held constant.</summary>
        /// <param name="state">Mode state, updated in place.</param>
        /// <param name="naturalFrequency">ω (rad/s).</param>
        /// <param name="dampingRatio">ζ.</param>
        /// <param name="forcing">F, e.g. Qₘ·a (m/s²).</param>
        /// <param name="deltaTime">Time to advance (s); non-positive values do nothing.</param>
        public static void Step(ref SloshModeState state, float naturalFrequency, float dampingRatio, float forcing,
            float deltaTime)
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
                // Damping on the new rate, solved for it: stable however thick the liquid.
                rate = (rate + (forcing - omegaSquared * amplitude) * h) / (1f + damping * h);
                amplitude += rate * h;
            }

            state.Amplitude = amplitude;
            state.Rate = rate;
        }
    }
}
