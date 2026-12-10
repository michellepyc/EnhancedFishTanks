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
        public void FoamBandWidth_IsTheMeniscusAtRest_GrowsWithFoam_AndFitsSmallCups()
        {
            Assert.AreEqual(LiquidEffectsMath.MeniscusWidth, LiquidEffectsMath.FoamBandWidth(0f, 0.5f), 1e-7f);
            Assert.AreEqual(LiquidEffectsMath.MeniscusWidth + LiquidEffectsMath.FoamBandWidthPerAmount,
                LiquidEffectsMath.FoamBandWidth(1f, 0.5f), 1e-7f);
            // A 4 cm cup: never more than a third of the radius.
            Assert.AreEqual(0.04f / 3f, LiquidEffectsMath.FoamBandWidth(1f, 0.04f), 1e-7f);
        }

        [Test]
        public void ThinLayerColor_LeavesWaterPale_AndColaDark()
        {
            var waterBody = new Color(0.08f, 0.42f, 0.48f, 0.95f);
            Color water = LiquidEffectsMath.ThinLayerColor(waterBody, 1.5f, new Vector3(1.4f, 0.9f, 0.7f), 0f, 0.015f);
            Assert.AreEqual(LiquidEffectsMath.MinimumStreamOpacity, water.a, 1e-6f, "clear water: the least opacity");
            // Lightened towards white by 0.6 · (1 − 0.3)²; water does not darken with thickness.
            Assert.AreEqual(Mathf.Lerp(waterBody.r, 1f, 0.6f * 0.7f * 0.7f), water.r, 1e-5f, "a pale glint");

            var colaBody = new Color(0.6f, 0.28f, 0.1f, 0.98f);
            Color cola = LiquidEffectsMath.ThinLayerColor(colaBody, 90f, new Vector3(0.6f, 0.85f, 1.4f), 0.8f, 0.015f);
            Assert.That(cola.a, Is.GreaterThan(0.6f), "1.5 cm of cola is mostly opaque");
            Color thinner = LiquidEffectsMath.ThinLayerColor(colaBody, 90f, new Vector3(0.6f, 0.85f, 1.4f), 0.8f, 0.004f);
            Assert.That(thinner.a, Is.LessThan(cola.a), "a thinner stream lets more through");
            Assert.That(cola.a, Is.LessThanOrEqualTo(colaBody.a + 1e-6f), "never more opaque than the body");
            Assert.That(cola.r, Is.LessThan(0.7f * colaBody.r), "thick cola darkens, as in the body shader");
            Assert.That(cola.g, Is.LessThan(0.7f * colaBody.g));
            Assert.That(cola.r, Is.GreaterThan(cola.b), "and stays reddish brown");
        }
    }
}
