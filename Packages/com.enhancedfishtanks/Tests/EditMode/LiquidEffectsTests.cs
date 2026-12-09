using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks the cosmetic-effect math: the 0–1 agitation level, capillary-gravity ripple frequencies, viscous
    /// smoothing of ripples, and the ripple amplitudes' steepness bound.
    /// </summary>
    public class LiquidEffectsTests
    {
        [Test]
        public void AgitationLevel_IsZeroAtRest_RisesMonotonically_AndSaturates()
        {
            Assert.AreEqual(0f, LiquidEffectsMath.AgitationLevel(0f));
            Assert.AreEqual(0f, LiquidEffectsMath.AgitationLevel(-3f), "negative agitation is treated as rest");
            Assert.AreEqual(1f - Mathf.Exp(-1f), LiquidEffectsMath.AgitationLevel(SloshMath.Gravity), 1e-5f);

            float previous = 0f;
            for (float a = 0.5f; a < 100f; a += 0.5f)
            {
                float level = LiquidEffectsMath.AgitationLevel(a);
                Assert.That(level, Is.GreaterThan(previous));
                Assert.That(level, Is.LessThanOrEqualTo(1f));
                previous = level;
            }

            Assert.That(previous, Is.GreaterThan(0.99f));
        }

        [Test]
        public void CapillaryGravityFrequency_MatchesTheDispersionRelation()
        {
            // λ = 2.6 cm: ω = √(9.81·241.66 + 7.3e-5·241.66³) ≈ 58.32 rad/s.
            float k = LiquidEffectsMath.RippleWavenumber(0);
            Assert.AreEqual(241.66f, k, 0.01f);
            Assert.AreEqual(58.32f, LiquidEffectsMath.CapillaryGravityFrequency(k), 0.05f);

            // Long waves: surface tension negligible, ω → √(g·k).
            Assert.AreEqual(Mathf.Sqrt(SloshMath.Gravity), LiquidEffectsMath.CapillaryGravityFrequency(1f), 1e-4f);

            // Shorter ripples are faster, and the frequencies the shader hard-codes match (58.32, 85.51, 138.59).
            Assert.AreEqual(85.51f, LiquidEffectsMath.CapillaryGravityFrequency(LiquidEffectsMath.RippleWavenumber(1)), 0.05f);
            Assert.AreEqual(138.59f, LiquidEffectsMath.CapillaryGravityFrequency(LiquidEffectsMath.RippleWavenumber(2)), 0.05f);
        }

        [Test]
        public void ViscousRippleFactor_KeepsWaterRipples_AndSmoothsHoney()
        {
            float shortest = LiquidEffectsMath.RippleWavenumber(LiquidEffectsMath.RippleCount - 1);
            float water = LiquidEffectsMath.ViscousRippleFactor(SloshMath.WaterKinematicViscosity, shortest);
            float oil = LiquidEffectsMath.ViscousRippleFactor(9e-5f, shortest);
            float honey = LiquidEffectsMath.ViscousRippleFactor(2e-3f, shortest);

            Assert.That(water, Is.GreaterThan(0.99f));
            Assert.That(oil, Is.LessThan(water).And.GreaterThan(honey));
            Assert.That(honey, Is.LessThan(0.12f));
        }

        [Test]
        public void RippleAmplitudes_StayWithinTheSteepnessBound_AndScaleWithAgitation()
        {
            Vector3 full = LiquidEffectsMath.RippleAmplitudes(1f, 1f, SloshMath.WaterKinematicViscosity);
            Vector3 rest = LiquidEffectsMath.RippleAmplitudes(1f, 0f, SloshMath.WaterKinematicViscosity);
            for (int i = 0; i < LiquidEffectsMath.RippleCount; i++)
            {
                float k = LiquidEffectsMath.RippleWavenumber(i);
                Assert.That(full[i] * k, Is.LessThanOrEqualTo(LiquidEffectsMath.RippleSteepness + 1e-6f));
                Assert.That(full[i] * k, Is.GreaterThan(0.98f * LiquidEffectsMath.RippleSteepness));
                Assert.AreEqual(LiquidEffectsMath.IdleRippleLevel * full[i], rest[i], 1e-9f);
            }

            Assert.AreEqual(Vector3.zero, LiquidEffectsMath.RippleAmplitudes(0f, 1f, SloshMath.WaterKinematicViscosity));
        }

        [Test]
        public void FoamTarget_KeepsRestFoam_AddsWhippedFoamOnlyAboveTheThreshold_AndClamps()
        {
            Assert.AreEqual(0.6f, LiquidEffectsMath.FoamTarget(0.6f, 0f), 1e-6f);
            Assert.AreEqual(0.04f, LiquidEffectsMath.FoamTarget(0.04f, LiquidEffectsMath.FoamAgitationThreshold), 1e-6f,
                "gentle handling must not whip up foam");
            Assert.AreEqual(1f, LiquidEffectsMath.FoamTarget(0f, 1f), 1e-6f);
            Assert.AreEqual(1f, LiquidEffectsMath.FoamTarget(0.6f, 0.9f), 1e-6f, "clamped to 1");
            Assert.That(LiquidEffectsMath.FoamTarget(0f, 0.5f), Is.GreaterThan(LiquidEffectsMath.FoamTarget(0f, 0.3f)));
        }

        [Test]
        public void LandingFoam_GrowsWithImpactSpeed_AndSaturates()
        {
            Assert.AreEqual(0f, LiquidEffectsMath.LandingFoam(0f));
            Assert.AreEqual(0.5f, LiquidEffectsMath.LandingFoam(0.5f * LiquidEffectsMath.FullFoamLandingSpeed), 1e-6f);
            Assert.AreEqual(1f, LiquidEffectsMath.LandingFoam(10f));
        }

        [Test]
        public void BubbleRiseSpeed_FollowsStokes_IsCappedInWater_AndHangsInHoney()
        {
            // Stokes: v = g·r²/(9ν). A 0.1 mm bubble in water: 9.81 · 1e-8 / 9e-6 ≈ 0.0109 m/s (below the cap).
            Assert.AreEqual(SloshMath.Gravity * 1e-8f / 9e-6f, LiquidEffectsMath.BubbleRiseSpeed(1e-4f, 1e-6f), 1e-6f);
            // A 0.6 mm bubble in water would exceed the Stokes regime: capped.
            Assert.AreEqual(LiquidEffectsMath.MaxBubbleRiseSpeed, LiquidEffectsMath.BubbleRiseSpeed(6e-4f, 1e-6f));
            // The same bubble in honey barely moves (well under a millimetre per second).
            Assert.That(LiquidEffectsMath.BubbleRiseSpeed(6e-4f, 2e-3f), Is.LessThan(0.001f).And.GreaterThan(0f));
        }

        [Test]
        public void Spray_StartsAboveTheRunUpSpeed_AndViscousLiquidsHoldTogether()
        {
            Assert.That(LiquidEffectsMath.SplashViscosityFactor(1e-6f), Is.GreaterThan(0.9f));
            Assert.That(LiquidEffectsMath.SplashViscosityFactor(9e-5f), Is.LessThan(0.25f).And.GreaterThan(0.1f));
            Assert.That(LiquidEffectsMath.SplashViscosityFactor(2e-3f), Is.LessThan(0.02f));

            Assert.AreEqual(0f, LiquidEffectsMath.SprayRate(LiquidEffectsMath.SprayRiseSpeed, 400f, 1e-6f));
            float water = LiquidEffectsMath.SprayRate(LiquidEffectsMath.SprayRiseSpeed + 0.5f, 400f, 1e-6f);
            Assert.AreEqual(0.5f * 400f * LiquidEffectsMath.SplashViscosityFactor(1e-6f), water, 1e-3f);
            Assert.That(LiquidEffectsMath.SprayRate(LiquidEffectsMath.SprayRiseSpeed + 0.5f, 400f, 2e-3f),
                Is.LessThan(0.02f * water));
        }

        [Test]
        public void BubbleRate_IsTheFizzAtRest_AndAddsShakeBubblesAboveTheThreshold()
        {
            Assert.AreEqual(25f, LiquidEffectsMath.BubbleRate(25f, 80f, 0f), 1e-5f);
            Assert.AreEqual(0f, LiquidEffectsMath.BubbleRate(0f, 80f, LiquidEffectsMath.FoamAgitationThreshold), 1e-5f);
            Assert.AreEqual(105f, LiquidEffectsMath.BubbleRate(25f, 80f, 1f), 1e-4f);
        }

        [Test]
        public void FoamBandWidth_IsTheMeniscusAtRest_GrowsWithFoam_AndFitsSmallCups()
        {
            Assert.AreEqual(LiquidEffectsMath.MeniscusWidth, LiquidEffectsMath.FoamBandWidth(0f, 0.5f), 1e-7f);
            Assert.AreEqual(LiquidEffectsMath.MeniscusWidth + LiquidEffectsMath.FoamBandWidthPerAmount,
                LiquidEffectsMath.FoamBandWidth(1f, 0.5f), 1e-7f);
            // A 4 cm cup: never more than a third of the radius.
            Assert.AreEqual(0.04f / 3f, LiquidEffectsMath.FoamBandWidth(1f, 0.04f), 1e-7f);
        }
    }
}
