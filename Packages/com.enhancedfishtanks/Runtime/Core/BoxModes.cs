using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Sloshing modes of a rectangular tank along one axis of length L: shapes ψₘ(x) = cos(mπ(x + L/2)/L),
    /// wavenumbers kₘ = mπ/L, and how horizontal acceleration drives them. Derivation: Documentation~/Physics.md §1.
    /// </summary>
    public static class BoxModes
    {
        /// <summary>Mode number m of the i-th simulated antisymmetric mode: 1, 3, 5, 7.</summary>
        public static int ModeNumber(int index)
        {
            return 2 * index + 1;
        }

        /// <summary>Mode number m of the i-th simulated symmetric mode: 2, 4.</summary>
        public static int EvenModeNumber(int index)
        {
            return 2 * index + 2;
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

        /// <summary>Weight of symmetric mode i in the vertical response: (2/m)², so 1 for m = 2 and ¼ for m = 4.</summary>
        public static float EvenModeResponseWeight(int index)
        {
            float ratio = 2f / EvenModeNumber(index);
            return ratio * ratio;
        }
    }
}
