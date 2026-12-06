using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks the fill-height rule: the surface sits at min + fill·(max − min) of the container's world-vertical
    /// extent, for upright and rotated boxes.
    /// </summary>
    public class FillLevelTests
    {
        private static readonly Vector3 HalfExtents = new Vector3(0.5f, 0.3f, 0.25f);
        private const float Tolerance = 1e-5f;

        [Test]
        public void UprightBox_VerticalExtentIsHalfHeight()
        {
            Assert.AreEqual(0.3f, VolumeMath.BoxVerticalHalfExtent(Quaternion.identity, HalfExtents), Tolerance);
        }

        [Test]
        public void BoxOnItsSide_VerticalExtentIsHalfWidth()
        {
            // Rolled 90° about Z: the 1.0 m width now stands vertically.
            Quaternion onSide = Quaternion.Euler(0f, 0f, 90f);
            Assert.AreEqual(0.5f, VolumeMath.BoxVerticalHalfExtent(onSide, HalfExtents), Tolerance);
        }

        [Test]
        public void TiltedBox_VerticalExtentReachesHighestCorner()
        {
            // Pitched 30° about X: the highest corner is h_y·cos30° + h_z·sin30° above the centre.
            Quaternion tilted = Quaternion.Euler(30f, 0f, 0f);
            float expected = 0.3f * Mathf.Cos(30f * Mathf.Deg2Rad) + 0.25f * Mathf.Sin(30f * Mathf.Deg2Rad);
            Assert.AreEqual(expected, VolumeMath.BoxVerticalHalfExtent(tilted, HalfExtents), Tolerance);
        }

        [TestCase(0f, -0.3f)]
        [TestCase(0.5f, 0f)]
        [TestCase(0.8f, 0.18f)]
        [TestCase(1f, 0.3f)]
        public void FillHeight_InterpolatesBetweenLowestAndHighestPoint(float fill, float expectedHeight)
        {
            Assert.AreEqual(expectedHeight, VolumeMath.FillHeight(0f, 0.3f, fill), Tolerance);
        }

        [Test]
        public void FillHeight_ClampsOutOfRangeFill()
        {
            Assert.AreEqual(0.3f, VolumeMath.FillHeight(0f, 0.3f, 2f), Tolerance);
            Assert.AreEqual(-0.3f, VolumeMath.FillHeight(0f, 0.3f, -1f), Tolerance);
        }
    }
}
