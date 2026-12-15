using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>The thick-liquid lean: slope from a normal, angle relaxation, the 85° hold and the mode amplitude.</summary>
    public class ViscousLeanTests
    {
        [Test]
        public void Slope_RecoversTheTiltOfANormal()
        {
            // n ∝ up − s·x̂: a surface rising towards −x by 0.3 per metre.
            Vector3 normal = (Vector3.up - 0.3f * Vector3.right).normalized;
            Assert.AreEqual(0.3f, ViscousLean.Slope(normal, Vector3.right), 1e-5f);
            Assert.AreEqual(0f, ViscousLean.Slope(normal, Vector3.forward), 1e-6f);
        }

        [Test]
        public void Relax_DecaysTheAngle_NotTheSlope()
        {
            // 60° held, one time constant later: 60°/e ≈ 22.1°, keeping the sign.
            float slope = -Mathf.Tan(60f * Mathf.Deg2Rad);
            float relaxed = ViscousLean.Relax(slope, 1.4f, 1.4f);
            Assert.AreEqual(-60f / Mathf.Exp(1f), Mathf.Atan(relaxed) * Mathf.Rad2Deg, 1e-3f);
        }

        [Test]
        public void Relax_HoldsASurfaceOnEndAt85Degrees_AndANonPositiveStepOnlyHolds()
        {
            Assert.AreEqual(Mathf.Tan(85f * Mathf.Deg2Rad), ViscousLean.Relax(1000f, 0f, 1f), 1e-3f);
            Assert.AreEqual(0.4f, ViscousLean.Relax(0.4f, 0f, 1f), 1e-6f);
            Assert.AreEqual(0.4f, ViscousLean.Relax(0.4f, -1f, 1f), 1e-6f);
        }

        [Test]
        public void Relax_WithWatersLevellingTime_IsLevelAtOnce()
        {
            const float k = 1.84f / 0.04f;
            float water = SloshDamping.LevellingTime(SloshMath.WaterKinematicViscosity, k, 0.1f);
            Assert.AreEqual(0f, ViscousLean.Relax(Mathf.Tan(30f * Mathf.Deg2Rad), 1f / 60f, water), 1e-6f);
        }

        [Test]
        public void Amplitude_GivesTheMeanSlope_AndZeroForAModeWithoutOne()
        {
            Assert.AreEqual(0.2f, ViscousLean.Amplitude(0.5f, 2.5f), 1e-6f);
            Assert.AreEqual(0f, ViscousLean.Amplitude(0.5f, 0f));
        }
    }
}
