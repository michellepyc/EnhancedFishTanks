using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Sloshing modes of an upright circular cylinder of radius R: antisymmetric modes J₁(ξₙr/R)·cosθ and the Bessel
    /// function behind them. Derivation: Documentation~/Physics.md §2.
    /// </summary>
    public static class CylinderModes
    {
        /// <summary>ξ₁₁ = 1.8412, the first zero of J₁′: sets the first sloshing mode.</summary>
        public const float FirstRoot = 1.8412f;

        /// <summary>Largest |J₁| anywhere (at x ≈ 1.8412); bounds the interior peaks of the normalised shapes.</summary>
        public const float BesselJ1Maximum = 0.58187f;

        /// <summary>Natural angular frequency (rad/s) of the first mode under standard gravity: ω² = (ξg/R)·tanh(ξh/R).</summary>
        public static float FirstModeFrequency(float radius, float depth)
        {
            return SloshMath.ModeFrequency(SloshMath.Gravity, FirstRoot / Mathf.Max(radius, 1e-4f), depth);
        }

        /// <summary>ξₙ, the n-th zero of J₁′ (1.8412, 5.3314, 8.5363, 11.7060).</summary>
        public static float Root(int index)
        {
            switch (index)
            {
                case 0: return 1.8412f;
                case 1: return 5.3314f;
                case 2: return 8.5363f;
                default: return 11.7060f;
            }
        }

        /// <summary>J₁(ξₙ), which normalises mode n to ±1 at the wall.</summary>
        public static float WallValue(int index)
        {
            switch (index)
            {
                case 0: return 0.581865f;
                case 1: return -0.346126f;
                case 2: return 0.273300f;
                default: return -0.233304f;
            }
        }

        /// <summary>Wavenumber kₙ = ξₙ/R (1/m).</summary>
        public static float Wavenumber(float radius, int index)
        {
            return Root(index) / Mathf.Max(radius, 1e-4f);
        }

        /// <summary>
        /// Shape of mode n along one horizontal axis at container coordinates (along, across):
        /// ψₙ = J₁(kₙr)/J₁(ξₙ) · along/r, r clamped to R. ±1 at the wall on the axis.
        /// </summary>
        public static float Shape(float radius, int index, float along, float across)
        {
            float r = Mathf.Sqrt(along * along + across * across);
            if (r < 1e-6f)
            {
                return 0f;
            }

            float clampedR = Mathf.Min(r, Mathf.Max(radius, 1e-4f));
            float k = Wavenumber(radius, index);
            return BesselJ1(k * clampedR) / WallValue(index) * (along / r);
        }

        /// <summary>Largest |ψₙ| anywhere: 1 for the first mode, more for higher modes with taller inner crests.</summary>
        public static float ShapeMaximum(int index)
        {
            return Mathf.Max(1f, BesselJ1Maximum / Mathf.Abs(WallValue(index)));
        }

        /// <summary>Forcing coefficient Qₙ = −2ξₙ·tanh(kₙh)/(ξₙ² − 1). Dimensionless.</summary>
        public static float ForcingCoefficient(float radius, int index, float depth)
        {
            float xi = Root(index);
            float k = Wavenumber(radius, index);
            return -2f * xi * SloshMath.Tanh(k * Mathf.Max(depth, SloshMath.MinimumDepth)) / (xi * xi - 1f);
        }

        /// <summary>Mean (least-squares) surface slope per unit amplitude: 4/(ξₙ²R).</summary>
        public static float MeanSlopeFactor(float radius, int index)
        {
            float xi = Root(index);
            return 4f / (xi * xi * Mathf.Max(radius, 1e-4f));
        }

        /// <summary>J₁(x), Numerical Recipes bessj1 (absolute error about 1e-8). The shaders use the same formula.</summary>
        public static float BesselJ1(float x)
        {
            double ax = System.Math.Abs((double)x);
            if (ax < 8.0)
            {
                double y = (double)x * x;
                double a1 = x * (72362614232.0 + y * (-7895059235.0 + y * (242396853.1 + y * (-2972611.439 +
                    y * (15704.48260 + y * -30.16036606)))));
                double a2 = 144725228442.0 + y * (2300535178.0 + y * (18583304.74 + y * (99447.43394 +
                    y * (376.9991397 + y))));
                return (float)(a1 / a2);
            }

            double z = 8.0 / ax;
            double zz = z * z;
            double xx = ax - 2.356194491;
            double p = 1.0 + zz * (0.183105e-2 + zz * (-0.3516396496e-4 + zz * (0.2457520174e-5 + zz * -0.240337019e-6)));
            double q = 0.04687499995 + zz * (-0.2002690873e-3 + zz * (0.8449199096e-5 + zz * (-0.88228987e-6 +
                zz * 0.105787412e-6)));
            double answer = System.Math.Sqrt(0.636619772 / ax) * (System.Math.Cos(xx) * p - z * System.Math.Sin(xx) * q);
            return (float)(x < 0f ? -answer : answer);
        }
    }
}
