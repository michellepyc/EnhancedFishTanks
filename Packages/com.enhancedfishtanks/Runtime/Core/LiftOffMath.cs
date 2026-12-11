using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Liquid lifted off the container floor: the air gap under it (m, ≥ 0) and how fast the gap changes (m/s),
    /// relative to the container along world up.
    /// </summary>
    public struct LiftOffState
    {
        /// <summary>Height of the air gap between the container's lowest point and the liquid (m).</summary>
        public float Gap;

        /// <summary>Rate of change of the gap (m/s): positive while the liquid rises away from the floor.</summary>
        public float Velocity;
    }

    /// <summary>
    /// Liquid leaving the floor when the container is pulled down faster than gravity, flying as one slug, and
    /// landing without a bounce. Details: Documentation~/Physics.md §5.
    /// </summary>
    public static class LiftOffMath
    {
        /// <summary>
        /// Advances the gap by one step; returns the impact speed (m/s) if the liquid landed during it, else 0.
        /// </summary>
        /// <param name="state">Gap and its rate; updated in place.</param>
        /// <param name="upwardAcceleration">The container's upward acceleration a_up (m/s²).</param>
        /// <param name="maxGap">Largest possible gap: all the air below the liquid (m).</param>
        /// <param name="deltaTime">Step length (s).</param>
        public static float Step(ref LiftOffState state, float upwardAcceleration, float maxGap, float deltaTime)
        {
            float relativeAcceleration = -(SloshMath.Gravity + upwardAcceleration);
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
        /// Rate (m/s) given to the lowest symmetric mode on landing, −s·v: the centre jumps up and the edges dip.
        /// </summary>
        /// <param name="splash">Strength s.</param>
        /// <param name="impactSpeed">Landing speed relative to the container (m/s, ≥ 0).</param>
        public static float LandingSplashRate(float splash, float impactSpeed)
        {
            return -splash * Mathf.Max(impactSpeed, 0f);
        }
    }
}
