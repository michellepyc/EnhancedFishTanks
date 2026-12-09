using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks the cylinder sloshing modes used for cups and bottles: the Bessel function, mode-shape normalisation,
    /// the analytic forcing and mean-slope factors against numerical integration, and the quasi-static steady state.
    /// </summary>
    public class CylinderSloshTests
    {
        private const float Radius = 0.04f;
        private const float Depth = 0.07f;

        [TestCase(1f, 0.4400506f)]
        [TestCase(5f, -0.3275791f)]
        [TestCase(10f, 0.0434727f)]
        [TestCase(-1f, -0.4400506f)]
        public void BesselJ1_MatchesReferenceValues(float x, float expected)
        {
            Assert.AreEqual(expected, SloshMath.BesselJ1(x), 1e-6f);
        }

        [Test]
        public void ModeRoots_AreStationaryPointsOfJ1_AndShapesAreOneAtTheWall()
        {
            for (int i = 0; i < SloshMath.ModesPerAxis; i++)
            {
                float xi = SloshMath.CylinderModeRoot(i);
                float derivative = (SloshMath.BesselJ1(xi + 1e-3f) - SloshMath.BesselJ1(xi - 1e-3f)) / 2e-3f;
                Assert.AreEqual(0f, derivative, 1e-3f, $"J1'({xi})");
                Assert.AreEqual(SloshMath.BesselJ1(xi), SloshMath.CylinderModeWallValue(i), 1e-5f);

                // +1 at the wall on the axis, −1 opposite, 0 across.
                Assert.AreEqual(1f, SloshMath.CylinderModeShape(Radius, i, Radius, 0f), 1e-4f);
                Assert.AreEqual(-1f, SloshMath.CylinderModeShape(Radius, i, -Radius, 0f), 1e-4f);
                Assert.AreEqual(0f, SloshMath.CylinderModeShape(Radius, i, 0f, Radius), 1e-5f);
                Assert.That(SloshMath.CylinderModeShapeMaximum(i), Is.GreaterThanOrEqualTo(1f));
            }
        }

        [Test]
        public void ForcingAndMeanSlopeFactors_MatchNumericalIntegration()
        {
            // Integrate over the disc in polar coordinates: ∬x·ψ dA, ∬ψ² dA, ∬x² dA.
            const int radialSteps = 400;
            const int angularSteps = 256;
            for (int i = 0; i < SloshMath.ModesPerAxis; i++)
            {
                double xPsi = 0.0;
                double psiSquared = 0.0;
                double xSquared = 0.0;
                for (int a = 0; a < radialSteps; a++)
                {
                    float r = (a + 0.5f) * Radius / radialSteps;
                    for (int b = 0; b < angularSteps; b++)
                    {
                        float theta = (b + 0.5f) * 2f * Mathf.PI / angularSteps;
                        float x = r * Mathf.Cos(theta);
                        float z = r * Mathf.Sin(theta);
                        double area = r * (Radius / radialSteps) * (2.0 * Mathf.PI / angularSteps);
                        float psi = SloshMath.CylinderModeShape(Radius, i, x, z);
                        xPsi += x * psi * area;
                        psiSquared += psi * psi * area;
                        xSquared += x * x * area;
                    }
                }

                // Projection of x onto ψ: 2R/(ξ² − 1) → forcing Q = −k tanh(kh)·projection.
                float xi = SloshMath.CylinderModeRoot(i);
                float k = SloshMath.CylinderModeWavenumber(Radius, i);
                float projection = (float)(xPsi / psiSquared);
                Assert.AreEqual(2f * Radius / (xi * xi - 1f), projection, 0.01f * Mathf.Abs(projection), $"mode {i}");
                Assert.AreEqual(-k * SloshMath.Tanh(k * Depth) * projection,
                    SloshMath.CylinderModeForcingCoefficient(Radius, i, Depth), 0.01f * Mathf.Abs(projection * k));

                float meanSlope = (float)(xPsi / xSquared);
                Assert.AreEqual(meanSlope, SloshMath.CylinderModeMeanSlopeFactor(Radius, i), 0.01f * meanSlope, $"mode {i}");
            }
        }

        [Test]
        public void ConstantAcceleration_AllCylinderModesFormTheTiltedPlane()
        {
            // Steady βₙ = Qₙa/ωₙ², and Σ βₙ·(mean-slope factor) must equal −a/g (four modes give 99.98 %).
            const float acceleration = 2f;
            float meanSlope = 0f;
            for (int i = 0; i < SloshMath.ModesPerAxis; i++)
            {
                float k = SloshMath.CylinderModeWavenumber(Radius, i);
                float omega = SloshMath.ModeFrequency(SloshMath.Gravity, k, Depth);
                float q = SloshMath.CylinderModeForcingCoefficient(Radius, i, Depth);
                var state = new SloshModeState();
                for (int f = 0; f < 240 * 5; f++)
                {
                    SloshMath.StepMode(ref state, omega, 0.3f, q * acceleration, 1f / 240f);
                }

                meanSlope += state.Amplitude * SloshMath.CylinderModeMeanSlopeFactor(Radius, i);
            }

            float quasiStatic = -acceleration / SloshMath.Gravity;
            Assert.AreEqual(quasiStatic, meanSlope, 0.01f * Mathf.Abs(quasiStatic));
        }
    }
}
