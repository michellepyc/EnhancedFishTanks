using EnhancedFishtanks.Containers;
using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks <see cref="LiquidLevel"/> and <see cref="ContainerShape"/>: fill fractions and volumes convert both
    /// ways, many tiny additions do not drift, adding and removing stop at full and empty, the rest level holds the
    /// volume at any tilt and is re-solved when the tilt changes, and the liquid above a level, the floating
    /// placement and the largest gap are right.
    /// </summary>
    public class LiquidLevelTests
    {
        private static readonly Vector3 Half = new Vector3(0.5f, 0.3f, 0.25f);

        [Test]
        public void BoxFill_BecomesAVolume_AndARestLevel()
        {
            var level = new LiquidLevel();
            level.SetFill01(0.8f);
            level.Update(Quaternion.identity, ContainerShape.Box(Half));
            // The inputs are floats, so the volume is exact to float precision.
            Assert.AreEqual(0.3 * 0.8, level.Volume, 1e-7);
            Assert.AreEqual(-0.3 + 0.48, level.RestLevel, 1e-6);
            Assert.AreEqual(0.8f, level.Fill01, 1e-6f);
            Assert.AreEqual(0.3, level.MaximumVolume, 1e-7);
        }

        [Test]
        public void TenThousandTinyAdditions_DoNotDrift()
        {
            var level = new LiquidLevel();
            level.SetFill01(0.3f);
            level.Update(Quaternion.identity, ContainerShape.Box(Half));
            double start = level.Volume;
            for (int i = 0; i < 10000; i++)
            {
                Assert.AreEqual(1e-7, level.Add(1e-7), 1e-15);
            }

            Assert.AreEqual(start + 1e-3, level.Volume, 1e-12);
            Assert.AreEqual((float)((start + 1e-3) / 0.3), level.Fill01, 1e-6f);
        }

        [Test]
        public void AddAndRemove_StopAtFullAndEmpty()
        {
            var level = new LiquidLevel();
            level.SetFill01(0.9f);
            level.Update(Quaternion.identity, ContainerShape.Box(Half));
            Assert.AreEqual(0.03, level.Add(1.0), 1e-7, "only the room left is taken");
            Assert.AreEqual(1f, level.Fill01, 1e-6f);
            Assert.AreEqual(0.3, level.Remove(5.0), 1e-7, "only what is there is removed");
            Assert.AreEqual(0.0, level.Volume, 1e-12);
            Assert.AreEqual(0.0, level.Add(-1.0));
        }

        [Test]
        public void LatheRestLevel_HoldsTheVolume_AtAnyTilt_AndIsResolvedWhenTheTiltChanges()
        {
            var radii = new float[LatheProfile.SampleCount];
            for (int i = 0; i < radii.Length; i++)
            {
                radii[i] = 0.04f;
            }

            ContainerShape cup = ContainerShape.Lathe(radii, 0.1f);
            var level = new LiquidLevel();
            level.SetFill01(0.5f);
            level.Update(Quaternion.identity, cup);
            Assert.AreEqual(Mathf.PI * 0.04 * 0.04 * 0.05, level.Volume, 1e-8);
            Assert.AreEqual(0.05, level.RestLevel, 1e-6);

            level.Update(Quaternion.Euler(0f, 0f, 60f), cup);
            Assert.AreNotEqual(0.05, level.RestLevel, "a new tilt must be solved again");
            Assert.AreEqual(level.Volume, level.VolumeBelow(level.RestLevel), 1e-9);
            Assert.AreEqual(0.5f, level.Fill01, 1e-6f, "tilting does not change how full it is");
        }

        [Test]
        public void LiquidAbove_IsTheSliceOverALevel()
        {
            var level = new LiquidLevel();
            level.SetFill01(0.5f);
            level.Update(Quaternion.identity, ContainerShape.Box(Half));
            // 1 cm under a 1 m × 0.5 m surface.
            Assert.AreEqual(0.005, level.LiquidAbove(level.RestLevel - 0.01), 1e-9);
            Assert.AreEqual(0.0, level.LiquidAbove(level.RestLevel + 0.01));
        }

        [Test]
        public void FloatingPlacement_KeepsTheVolume_UpToTheLargestGap()
        {
            var level = new LiquidLevel();
            level.SetFill01(0.5f);
            level.Update(Quaternion.Euler(10f, 0f, 20f), ContainerShape.Box(Half));
            level.Place(0.0, out double bottom, out double surface);
            Assert.AreEqual(level.LevelMin, bottom, 1e-12);
            Assert.AreEqual(level.RestLevel, surface, 1e-12);

            level.Place(0.05, out bottom, out surface);
            Assert.AreEqual(level.Volume, level.VolumeBelow(surface) - level.VolumeBelow(bottom), 1e-9);

            // Upright and half full, the liquid can float up by the other half of the height.
            level.Update(Quaternion.identity, ContainerShape.Box(Half));
            Assert.AreEqual(0.3, level.MaxGap, 1e-6);
        }

        [Test]
        public void EditingTheShape_KeepsAPouredVolume_ButRescalesAnAuthoredFill()
        {
            var level = new LiquidLevel();
            level.SetFill01(0.5f);
            level.Update(Quaternion.identity, ContainerShape.Box(Half));
            level.Update(Quaternion.identity, ContainerShape.Box(2f * Half));
            Assert.AreEqual(0.5f, level.Fill01, 1e-6f, "an authored fill stays a fraction");

            level.Remove(0.1);
            double poured = level.Volume;
            level.Update(Quaternion.identity, ContainerShape.Box(3f * Half));
            Assert.AreEqual(poured, level.Volume, 1e-12, "a poured volume is kept");
        }
    }
}
