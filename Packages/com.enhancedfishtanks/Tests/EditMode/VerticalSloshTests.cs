using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks the vertical-shaking parts of the slosh model: Bessel J₀ and the axisymmetric cylinder modes, the
    /// imperfection seed, and parametric (Faraday) resonance against the damped Mathieu threshold a/g ≈ 4ζ.
    /// </summary>
    public class VerticalSloshTests
    {
        [TestCase(1f, 0.7651977f)]
        [TestCase(5f, -0.1775968f)]
        [TestCase(10f, -0.2459358f)]
        public void BesselJ0_MatchesReferenceValues(float x, float expected)
        {
            Assert.AreEqual(expected, SloshMath.BesselJ0(x), 1e-6f);
        }

        [Test]
        public void AxisymmetricModes_AreOneAtTheWall_AndAddNoVolume()
        {
            const float radius = 0.04f;
            for (int i = 0; i < SloshMath.EvenModesPerAxis; i++)
            {
                Assert.AreEqual(1f, SloshMath.CylinderAxisymmetricShape(radius, i, radius), 1e-4f);
                Assert.AreEqual(SloshMath.CylinderAxisymmetricShapeMaximum(i),
                    Mathf.Abs(SloshMath.CylinderAxisymmetricShape(radius, i, 0f)), 1e-3f);

                // ∬ψ dA = 2π ∫ψ(r) r dr over the disc must vanish.
                double integral = 0.0;
                const int steps = 4000;
                for (int s = 0; s < steps; s++)
                {
                    float r = (s + 0.5f) * radius / steps;
                    integral += SloshMath.CylinderAxisymmetricShape(radius, i, r) * r * (radius / steps);
                }

                Assert.AreEqual(0.0, integral, 1e-7, $"mode {i}");
            }
        }

        [Test]
        public void EvenBoxModes_AddNoVolume_AndIgnoreHorizontalShaking()
        {
            for (int i = 0; i < SloshMath.EvenModesPerAxis; i++)
            {
                int m = SloshMath.EvenModeNumber(i);
                Assert.AreEqual(0f, SloshMath.ModeForcingCoefficient(1f, m, 0.48f));
                Assert.AreEqual(0f, SloshMath.ModeMeanSlopeFactor(1f, m));
                double integral = 0.0;
                const int steps = 4000;
                for (int s = 0; s < steps; s++)
                {
                    integral += SloshMath.ModeShape(1f, m, -0.5f + (s + 0.5f) / steps) / steps;
                }

                Assert.AreEqual(0.0, integral, 1e-6, $"mode {m}");
            }
        }

        [Test]
        public void ImperfectionSeed_IsZeroForAStillTank_AndAlternatesSign()
        {
            Assert.AreEqual(0f, SloshMath.ImperfectionForcing(1e-3f, 0f, 0));
            float a = SloshMath.ImperfectionForcing(1e-3f, 5f, 0);
            float b = SloshMath.ImperfectionForcing(1e-3f, 5f, 1);
            Assert.AreEqual(5e-3f, a, 1e-7f);
            Assert.AreEqual(-a, b, 1e-7f);
        }

        [TestCase(0.12f)]
        [TestCase(0.04f)]
        public void VerticalShakingAtTwiceTheFrequency_FollowsMathieuGrowthRate(float relativeAmplitude)
        {
            // Damped Mathieu equation β̈ + 2ζω₀β̇ + ω₀²(1 + ε cos 2ω₀t)β = 0 (vertical shaking with a = ε·g at
            // twice the mode frequency). At exact resonance the amplitude changes at the rate μ = (ε/4 − ζ)·ω₀
            // (first instability tongue): it grows when ε > 4ζ and decays when ε < 4ζ (Benjamin & Ursell 1954).
            // With ζ = 0.02 the threshold is ε = 0.08: ε = 0.12 must grow, ε = 0.04 must decay, both at about μ.
            const float zeta = 0.02f;
            const float dt = 1f / 240f;
            float omega0 = SloshMath.RectangularFrequency(1f, 0.48f);
            var state = new SloshModeState { Amplitude = 1e-3f };
            float t = 0f;
            float envelopeAt10 = 0f;
            for (int i = 0; i < 240 * 30; i++)
            {
                // ω² ∝ g_eff = g(1 + ε cos 2ω₀t): the same way LiquidSlosh feeds vertical acceleration in.
                float omega = omega0 * Mathf.Sqrt(1f + relativeAmplitude * Mathf.Cos(2f * omega0 * t));
                SloshMath.StepMode(ref state, omega, zeta, 0f, dt);
                t += dt;
                if (i == 240 * 10)
                {
                    envelopeAt10 = SloshMath.ModeEnvelope(state, omega0);
                }
            }

            // Measured over 20 s, after the start-up transient has settled onto the growing/decaying solution.
            float measuredRate = Mathf.Log(SloshMath.ModeEnvelope(state, omega0) / envelopeAt10) / 20f;
            float theoreticalRate = (relativeAmplitude / 4f - zeta) * omega0;
            Assert.AreEqual(Mathf.Sign(theoreticalRate), Mathf.Sign(measuredRate), "grows/decays the wrong way");
            Assert.AreEqual(theoreticalRate, measuredRate, 0.3f * Mathf.Abs(theoreticalRate));
        }
    }
}
