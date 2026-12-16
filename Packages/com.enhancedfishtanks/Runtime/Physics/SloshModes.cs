// Sloshing mode shapes, wavenumbers and forcing: BoxModes for a rectangular tank and CylinderModes for an
// upright cylinder such as a cup or bottle (Bessel functions). Physics.md §2.

using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Sloshing modes of a rectangular tank along one axis of length L: shapes ψₘ(x) = cos(mπ(x + L/2)/L),
    /// wavenumbers kₘ = mπ/L, and how horizontal acceleration drives them. Derivation: Physics.md §1.
    /// </summary>
    public static class BoxModes
    {
        /// <summary>Mode number m of the i-th simulated antisymmetric mode: 1, 3, 5, 7.</summary>
        public static int ModeNumber(int index)
        {
            return 2 * index + 1;
        }

        /// <summary>Wavenumber kₘ = mπ/L (1/m).</summary>
        public static float Wavenumber(float length, int modeNumber)
        {
            return modeNumber * Mathf.PI / Mathf.Max(length, 1e-4f);
        }

        /// <summary>Natural angular frequency (rad/s) of the first mode under standard gravity: ω² = (πg/L)·tanh(πh/L).</summary>
        public static float FirstModeFrequency(float length, float depth)
        {
            return SloshMath.ModeFrequency(SloshMath.Gravity, Wavenumber(length, 1), depth);
        }

        /// <summary>Mode shape ψₘ(x), x from the tank centre and clamped to the tank; ±1 at the walls.</summary>
        public static float Shape(float length, int modeNumber, float x)
        {
            float l = Mathf.Max(length, 1e-4f);
            float q = Mathf.Clamp(x, -0.5f * l, 0.5f * l);
            return Mathf.Cos(modeNumber * Mathf.PI * (q + 0.5f * l) / l);
        }

        /// <summary>dψₘ/dx = −kₘ·sin(kₘ(x + L/2)) (1/m), zero outside the tank.</summary>
        public static float ShapeSlope(float length, int modeNumber, float x)
        {
            float l = Mathf.Max(length, 1e-4f);
            if (x < -0.5f * l || x > 0.5f * l)
            {
                return 0f;
            }

            float k = modeNumber * Mathf.PI / l;
            return -k * Mathf.Sin(k * (x + 0.5f * l));
        }

        /// <summary>
        /// Forcing coefficient Qₘ in β̈ + 2ζωβ̇ + ω²β = Qₘ·a: k·tanh(kh)·4L/(m²π²) for odd m, 0 for even m.
        /// Dimensionless.
        /// </summary>
        public static float ForcingCoefficient(float length, int modeNumber, float depth)
        {
            if (modeNumber % 2 == 0)
            {
                return 0f;
            }

            float l = Mathf.Max(length, 1e-4f);
            float k = Wavenumber(l, modeNumber);
            float h = Mathf.Max(depth, SloshMath.MinimumDepth);
            return k * SloshMath.Tanh(k * h) * 4f * l / (modeNumber * modeNumber * Mathf.PI * Mathf.PI);
        }

        /// <summary>Mean (least-squares) surface slope per unit amplitude: −24/(m²π²L) for odd m, 0 for even m.</summary>
        public static float MeanSlopeFactor(float length, int modeNumber)
        {
            if (modeNumber % 2 == 0)
            {
                return 0f;
            }

            return -24f / (modeNumber * modeNumber * Mathf.PI * Mathf.PI * Mathf.Max(length, 1e-4f));
        }
    }

    /// <summary>
    /// Sloshing modes of an upright circular cylinder of radius R: antisymmetric modes J₁(ξₙr/R)·cosθ and the Bessel
    /// function behind them. Derivation: Physics.md §2.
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
