using EnhancedFishtanks.Tank;
using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks the box signed distance (value and inward normal) at the centre, near every wall, outside a face and
    /// outside a corner, plus the closest-point and random-point queries, both on the pure math and through a
    /// rotated <see cref="BoxTankVolume"/> component.
    /// </summary>
    public class BoxTankVolumeTests
    {
        private const float Tolerance = 1e-5f;

        // Default tank: 1.0 × 0.6 × 0.5 m inner size.
        private static readonly Vector3 HalfExtents = new Vector3(0.5f, 0.3f, 0.25f);

        [Test]
        public void Centre_DistanceIsSmallestHalfExtent()
        {
            float distance = VolumeMath.BoxSignedDistance(Vector3.zero, HalfExtents, out Vector3 normal);

            // The nearest walls from the centre are the front/back ones, 0.25 m away along Z.
            Assert.AreEqual(0.25f, distance, Tolerance);
            Assert.AreEqual(1f, Mathf.Abs(normal.z), Tolerance);
            Assert.AreEqual(1f, normal.magnitude, Tolerance);
        }

        [TestCase(0.45f, 0f, 0f, 0.05f, -1f, 0f, 0f)]
        [TestCase(-0.45f, 0f, 0f, 0.05f, 1f, 0f, 0f)]
        [TestCase(0f, 0.28f, 0f, 0.02f, 0f, -1f, 0f)]
        [TestCase(0f, -0.28f, 0f, 0.02f, 0f, 1f, 0f)]
        [TestCase(0f, 0f, 0.24f, 0.01f, 0f, 0f, -1f)]
        [TestCase(0f, 0f, -0.24f, 0.01f, 0f, 0f, 1f)]
        public void NearEachWall_DistanceAndNormalPointInward(float px, float py, float pz, float expectedDistance,
            float nx, float ny, float nz)
        {
            float distance = VolumeMath.BoxSignedDistance(new Vector3(px, py, pz), HalfExtents, out Vector3 normal);

            Assert.AreEqual(expectedDistance, distance, Tolerance);
            AssertVector(new Vector3(nx, ny, nz), normal);
        }

        [Test]
        public void OutsideFace_NegativeDistance_NormalPointsBack()
        {
            float distance = VolumeMath.BoxSignedDistance(new Vector3(0.7f, 0.1f, 0f), HalfExtents, out Vector3 normal);

            Assert.AreEqual(-0.2f, distance, Tolerance);
            AssertVector(new Vector3(-1f, 0f, 0f), normal);
        }

        [Test]
        public void OutsideCorner_DistanceToCorner_NormalPointsDiagonallyBack()
        {
            // 0.1 m past the corner on every axis: distance √3 · 0.1.
            Vector3 point = HalfExtents + new Vector3(0.1f, 0.1f, 0.1f);
            float distance = VolumeMath.BoxSignedDistance(point, HalfExtents, out Vector3 normal);

            Assert.AreEqual(-Mathf.Sqrt(3f) * 0.1f, distance, Tolerance);
            AssertVector(-new Vector3(1f, 1f, 1f).normalized, normal);
        }

        [Test]
        public void ClosestPointInside_ClampsWithMargin_AndKeepsInsidePoints()
        {
            Vector3 clamped = VolumeMath.BoxClosestPointInside(new Vector3(2f, -2f, 0.1f), HalfExtents, 0.05f);
            AssertVector(new Vector3(0.45f, -0.25f, 0.1f), clamped);

            Vector3 inside = new Vector3(0.1f, 0.1f, 0.1f);
            AssertVector(inside, VolumeMath.BoxClosestPointInside(inside, HalfExtents, 0.05f));

            // A margin larger than a half extent collapses that axis to the centre plane.
            Vector3 collapsed = VolumeMath.BoxClosestPointInside(new Vector3(0f, 0f, 0.2f), HalfExtents, 0.3f);
            Assert.AreEqual(0f, collapsed.z, Tolerance);
        }

        [Test]
        public void RandomPointInside_RespectsMargin_AndIsDeterministic()
        {
            const float margin = 0.05f;
            var first = new System.Random(1234);
            var second = new System.Random(1234);

            for (int i = 0; i < 1000; i++)
            {
                Vector3 a = VolumeMath.BoxRandomPointInside(HalfExtents, margin, first);
                Vector3 b = VolumeMath.BoxRandomPointInside(HalfExtents, margin, second);

                Assert.AreEqual(a, b);
                float distance = VolumeMath.BoxSignedDistance(a, HalfExtents, out _);
                Assert.That(distance, Is.GreaterThanOrEqualTo(margin - Tolerance));
            }
        }

        [Test]
        public void Component_AppliesTankPositionAndRotation()
        {
            var tank = new GameObject("BoxTankVolumeTest");
            try
            {
                tank.transform.SetPositionAndRotation(new Vector3(3f, 1f, -2f), Quaternion.Euler(0f, 90f, 0f));
                var volume = tank.AddComponent<BoxTankVolume>();

                // Local +X (the 1.0 m width) now points along world −Z. A point 0.45 m along local +X is 0.05 m
                // from that wall, and the inward normal is local −X = world +Z.
                Vector3 world = tank.transform.position + tank.transform.rotation * new Vector3(0.45f, 0f, 0f);
                float distance = volume.SignedDistanceToWall(world, out Vector3 normal);

                Assert.AreEqual(0.05f, distance, 1e-4f);
                AssertVector(tank.transform.rotation * Vector3.left, normal);

                Vector3 bounded = volume.ClosestPointInside(tank.transform.position + new Vector3(0f, 5f, 0f), 0f);
                Assert.AreEqual(tank.transform.position.y + 0.3f, bounded.y, 1e-4f);

                Assert.AreEqual(new Vector3(1f, 0.6f, 0.5f), volume.LocalBounds.size);
            }
            finally
            {
                Object.DestroyImmediate(tank);
            }
        }

        private static void AssertVector(Vector3 expected, Vector3 actual)
        {
            Assert.AreEqual(expected.x, actual.x, Tolerance, "x");
            Assert.AreEqual(expected.y, actual.y, Tolerance, "y");
            Assert.AreEqual(expected.z, actual.z, Tolerance, "z");
        }
    }
}
