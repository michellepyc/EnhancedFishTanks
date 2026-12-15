using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Viscous levelling of a liquid too thick to slosh: after a tilt its surface first turns with the container, then
    /// its tilt angle relaxes to level over <see cref="SloshDamping.LevellingTime"/>. Slopes are tan of the tilt along
    /// one horizontal axis, with the surface normal n ∝ up − s_x·x̂ − s_z·ẑ. Sources: Documentation~/Physics.md §3.
    /// </summary>
    public static class ViscousLean
    {
        /// <summary>Steepest lean held, in degrees: beyond it the surface would stand on end.</summary>
        public const float MaximumAngleDegrees = 85f;

        /// <summary>
        /// Slope s = −(n·axis)/n_y of a surface normal <paramref name="normal"/> along a horizontal unit
        /// <paramref name="axis"/>. A normal tipped past horizontal gives a steep slope that <see cref="Relax"/> holds
        /// at <see cref="MaximumAngleDegrees"/>.
        /// </summary>
        public static float Slope(Vector3 normal, Vector3 axis)
        {
            return -Vector3.Dot(normal, axis) / Mathf.Max(normal.y, 1e-3f);
        }

        /// <summary>
        /// One step of a lean slope relaxing to level: its angle decays as e^(−Δt/τ) (decaying the slope instead
        /// would barely move a steep surface) and is held at <see cref="MaximumAngleDegrees"/>. A non-positive step
        /// only applies the hold.
        /// </summary>
        /// <param name="slope">The lean slope s along one axis.</param>
        /// <param name="deltaTime">Step length Δt (s).</param>
        /// <param name="levellingTime">τ (s), from <see cref="SloshDamping.LevellingTime"/>.</param>
        public static float Relax(float slope, float deltaTime, float levellingTime)
        {
            float angle = Mathf.Min(Mathf.Atan(Mathf.Abs(slope)), MaximumAngleDegrees * Mathf.Deg2Rad);
            if (deltaTime > 0f)
            {
                angle *= Mathf.Exp(-deltaTime / Mathf.Max(levellingTime, 1e-6f));
            }

            return Mathf.Sign(slope) * Mathf.Tan(angle);
        }

        /// <summary>
        /// First-mode amplitude (m) whose mean slope is <paramref name="slope"/>, for a mode with mean-slope factor
        /// <paramref name="meanSlopeFactor"/> (slope per metre of amplitude); 0 for a mode with no mean slope.
        /// </summary>
        public static float Amplitude(float slope, float meanSlopeFactor)
        {
            return Mathf.Abs(meanSlopeFactor) > 1e-6f ? slope / meanSlopeFactor : 0f;
        }
    }
}
