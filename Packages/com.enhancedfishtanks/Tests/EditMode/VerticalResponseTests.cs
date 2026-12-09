using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks the direct reactions to vertical motion: the vertical response of the symmetric modes (steady state,
    /// sign, weights), liquid lifting off the floor (only past −g, ballistic flight, inelastic stops) and the landing
    /// splash.
    /// </summary>
    public class VerticalResponseTests
    {
        [Test]
        public void SteadyLift_HoldsTheEdgesUpByTheResponseFractionPerG()
        {
            // Box mode m = 2 in a 1 m tank, 0.48 m deep, lifted at a steady 2 m/s²: β → c·w·ℓ·a/g.
            const float response = 0.1f;
            const float halfWidth = 0.5f;
            const float depth = 0.48f;
            const float upward = 2f;
            float k = 2f * Mathf.PI;
            float omega = SloshMath.ModeFrequency(SloshMath.Gravity, k, depth);
            float forcing = SloshMath.VerticalResponseForcing(response, 1f, halfWidth, k, depth, upward);

            var state = new SloshModeState();
            for (int i = 0; i < 240 * 20; i++)
            {
                SloshMath.StepMode(ref state, omega, 0.3f, forcing, 1f / 240f);
            }

            float expected = response * halfWidth * upward / SloshMath.Gravity;
            Assert.That(state.Amplitude, Is.GreaterThan(0f), "lifting must raise the edges (positive β)");
            Assert.AreEqual(expected, state.Amplitude, 0.01f * expected);
        }

        [Test]
        public void VerticalResponse_IsZeroForIdealFluidOrStillContainer()
        {
            Assert.AreEqual(0f, SloshMath.VerticalResponseForcing(0f, 1f, 0.5f, 6.28f, 0.48f, 5f));
            Assert.AreEqual(0f, SloshMath.VerticalResponseForcing(0.1f, 1f, 0.5f, 6.28f, 0.48f, 0f));
        }

        [Test]
        public void ResponseWeights_FallOffWithTheSquareOfTheWavenumber()
        {
            Assert.AreEqual(1f, SloshMath.EvenModeResponseWeight(0), 1e-6f);
            Assert.AreEqual(0.25f, SloshMath.EvenModeResponseWeight(1), 1e-6f);
            Assert.AreEqual(1f, SloshMath.CylinderAxisymmetricResponseWeight(0), 1e-6f);
            Assert.AreEqual(0.2983f, SloshMath.CylinderAxisymmetricResponseWeight(1), 1e-3f);
        }

        [TestCase(0f)]
        [TestCase(-9f)]
        [TestCase(20f)]
        public void Liquid_StaysOnTheFloorUnlessPulledDownFasterThanGravity(float upward)
        {
            var state = new LiftOffState();
            for (int i = 0; i < 60; i++)
            {
                Assert.AreEqual(0f, SloshMath.StepLiftOff(ref state, upward, 0.1f, 1f / 60f));
            }

            Assert.AreEqual(0f, state.Gap);
            Assert.AreEqual(0f, state.Velocity);
        }

        [Test]
        public void PulledDownAtTwoG_LiquidFliesBallistically_AndLandsAtTheMirroredSpeed()
        {
            // Container pulled down at 2g for 0.1 s: relative to it the liquid rises at +g. Then the container moves
            // steadily (a_up = 0) and the liquid falls back at −g. Ballistic flight: v₁ = g·t₁, gap₁ = ½g·t₁², and
            // it lands at √(v₁² + 2g·gap₁) = √2·g·t₁ after a further (v₁ + v_land)/g.
            const float dt = 1e-3f;
            const float pullTime = 0.1f;
            var state = new LiftOffState();
            float time = 0f;
            float impactSpeed = 0f;
            float maxGap = 0f;
            while (time < 2f && impactSpeed == 0f)
            {
                float upward = time < pullTime ? -2f * SloshMath.Gravity : 0f;
                impactSpeed = SloshMath.StepLiftOff(ref state, upward, 1f, dt);
                maxGap = Mathf.Max(maxGap, state.Gap);
                time += dt;
            }

            float launchSpeed = SloshMath.Gravity * pullTime;
            float expectedImpact = Mathf.Sqrt(2f) * launchSpeed;
            float expectedLanding = pullTime + (launchSpeed + expectedImpact) / SloshMath.Gravity;
            Assert.AreEqual(expectedImpact, impactSpeed, 0.02f * expectedImpact);
            Assert.AreEqual(expectedLanding, time, 0.01f);
            // Highest point: gap₁ + v₁²/2g = g·t₁².
            Assert.AreEqual(SloshMath.Gravity * pullTime * pullTime, maxGap, 0.02f * maxGap);
            Assert.AreEqual(0f, state.Gap);
        }

        [Test]
        public void FloatingLiquid_StopsAtTheTop()
        {
            var state = new LiftOffState();
            for (int i = 0; i < 120; i++)
            {
                SloshMath.StepLiftOff(ref state, -3f * SloshMath.Gravity, 0.05f, 1f / 60f);
            }

            Assert.AreEqual(0.05f, state.Gap, 1e-6f);
            Assert.That(state.Velocity, Is.LessThanOrEqualTo(0f));
        }

        [Test]
        public void LandingSplash_ThrowsTheCentreUp_AndOnlyForARealImpact()
        {
            // Positive β raises the walls, so a negative rate raises the centre.
            Assert.AreEqual(-0.3f, SloshMath.LandingSplashRate(0.3f, 1f), 1e-6f);
            Assert.AreEqual(0f, SloshMath.LandingSplashRate(0.3f, -1f));
            Assert.AreEqual(0f, SloshMath.LandingSplashRate(0f, 2f));
        }
    }
}
