using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Damping ratios of the sloshing modes: the boundary layer on the walls (box or cylinder), viscosity in the
    /// bulk of the liquid, and the extra loss of large, breaking waves; and how slowly a very viscous liquid levels.
    /// Sources: Documentation~/Physics.md §3.
    /// </summary>
    public static class SloshDamping
    {
        /// <summary>
        /// Wall boundary-layer damping of mode n along one axis of a box (Keulegan 1959):
        /// ζ = √(ν/(2w²ω))·[w/b + 1 + 2πn(½ − h/w)/sinh(2πnh/w)].
        /// </summary>
        /// <param name="kinematicViscosity">ν (m²/s).</param>
        /// <param name="length">Length along the sloshing direction, w (m).</param>
        /// <param name="breadth">Breadth across it, b (m).</param>
        /// <param name="depth">Liquid depth, h (m).</param>
        /// <param name="naturalFrequency">ω of the mode (rad/s).</param>
        /// <param name="modeNumber">n (1 for the first mode).</param>
        public static float BoxWalls(float kinematicViscosity, float length, float breadth, float depth,
            float naturalFrequency, int modeNumber = 1)
        {
            float nu = Mathf.Max(kinematicViscosity, 0f);
            float w = Mathf.Max(length, 1e-4f);
            float b = Mathf.Max(breadth, 1e-4f);
            float h = Mathf.Max(depth, SloshMath.MinimumDepth);
            float omega = Mathf.Max(naturalFrequency, 1e-3f);
            float n = Mathf.Max(modeNumber, 1);
            float bottom = 2f * Mathf.PI * n * (0.5f - h / w) / SloshMath.Sinh(2f * Mathf.PI * n * h / w);
            return Mathf.Sqrt(nu / (2f * w * w * omega)) * (w / b + 1f + bottom);
        }

        /// <summary>
        /// Wall boundary-layer damping of the first mode of a flat-bottomed cylinder (Stephens et al. 1962):
        /// ζ = 0.83·√Re₁·tanh(1.84h/R)·[1 + 2(1 − h/R)/cosh(3.68h/R)], Re₁ = ν/(√g·R^1.5).
        /// </summary>
        public static float CylinderWalls(float kinematicViscosity, float radius, float depth)
        {
            float r = Mathf.Max(radius, 1e-4f);
            float depthRatio = Mathf.Max(depth, SloshMath.MinimumDepth) / r;
            float inverseReynolds = Mathf.Max(kinematicViscosity, 0f) /
                                    (Mathf.Sqrt(SloshMath.Gravity) * Mathf.Pow(r, 1.5f));
            return 0.83f * Mathf.Sqrt(inverseReynolds) * SloshMath.Tanh(1.84f * depthRatio) *
                   (1f + 2f * (1f - depthRatio) / SloshMath.Cosh(3.68f * depthRatio));
        }

        /// <summary>Damping from viscosity in the bulk of the liquid: ζ = 2νk²/ω (Lamb 1932, §348).</summary>
        public static float Bulk(float kinematicViscosity, float wavenumber, float naturalFrequency)
        {
            return 2f * Mathf.Max(kinematicViscosity, 0f) * wavenumber * wavenumber /
                   Mathf.Max(naturalFrequency, 1e-3f);
        }

        /// <summary>
        /// Time constant (s) over which a liquid too viscous to slosh flows level again after its container tilts:
        /// τ = 2νk/g in deep liquid (Lamb 1932, §349), or the longer τ = 3ν/(g·h³·k²) of a shallow layer (Orchard
        /// 1962). Water and oil level within microseconds, thick honey in a bottle in about a second.
        /// </summary>
        /// <param name="kinematicViscosity">ν (m²/s).</param>
        /// <param name="wavenumber">k of the first mode along the axis (rad/m).</param>
        /// <param name="depth">Liquid depth, h (m).</param>
        public static float LevellingTime(float kinematicViscosity, float wavenumber, float depth)
        {
            float nu = Mathf.Max(kinematicViscosity, 0f);
            float k = Mathf.Max(wavenumber, 1e-4f);
            float h = Mathf.Max(depth, SloshMath.MinimumDepth);
            float deep = 2f * nu * k / SloshMath.Gravity;
            float shallow = 3f * nu / (SloshMath.Gravity * h * h * h * k * k);
            return Mathf.Max(deep, shallow);
        }

        /// <summary>
        /// Extra damping of large, steep or breaking waves: ζ = c · (wave height at the wall / tank length).
        /// c is a tuning parameter.
        /// </summary>
        public static float LargeAmplitude(float coefficient, float relativeWallHeight)
        {
            return Mathf.Max(coefficient, 0f) * Mathf.Abs(relativeWallHeight);
        }
    }
}
