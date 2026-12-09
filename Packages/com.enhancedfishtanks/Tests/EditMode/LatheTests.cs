using EnhancedFishtanks.Containers;
using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks lathed-container geometry: profile interpolation, signed distance (centre, wall, floor, neck,
    /// outside), closest and random points, the bounding extent, and the generated meshes (closed, outward-facing,
    /// right volume, open at the top).
    /// </summary>
    public class LatheTests
    {
        private const float Tolerance = 1e-5f;

        // Cup: straight 4 cm radius, 10 cm tall.
        private const float CupRadius = 0.04f;
        private const float CupHeight = 0.10f;

        // Bottle: 4 cm body to 60 % of 25 cm, cosine shoulder down to a 1.2 cm neck by 85 %.
        private const float BottleHeight = 0.25f;

        [Test]
        public void RadiusAt_InterpolatesLinearly_AndClampsOutside()
        {
            var radii = new float[LatheProfile.SampleCount];
            for (int i = 0; i < radii.Length; i++)
            {
                radii[i] = 0.01f + 0.002f * i;
            }

            const float height = 0.15f;
            // Halfway between samples 2 (0.014) and 3 (0.016).
            Assert.AreEqual(0.015f, LatheMath.RadiusAt(radii, height, height * 2.5f / 15f), Tolerance);
            Assert.AreEqual(radii[0], LatheMath.RadiusAt(radii, height, -1f), Tolerance);
            Assert.AreEqual(radii[15], LatheMath.RadiusAt(radii, height, 5f), Tolerance);
            Assert.AreEqual(radii[15], LatheMath.MaxRadius(radii), Tolerance);
        }

        [Test]
        public void SignedDistance_Centre_Wall_Floor()
        {
            float[] cup = CupRadii();

            // Centre: the side wall (4 cm) is nearer than the floor or top (5 cm).
            Assert.AreEqual(CupRadius, LatheMath.SignedDistance(new Vector3(0f, 0.05f, 0f), cup, CupHeight, out _),
                Tolerance);

            float wall = LatheMath.SignedDistance(new Vector3(0.035f, 0.05f, 0f), cup, CupHeight, out Vector3 wallNormal);
            Assert.AreEqual(0.005f, wall, Tolerance);
            AssertVector(Vector3.left, wallNormal);

            float floor = LatheMath.SignedDistance(new Vector3(0f, 0.002f, 0.01f), cup, CupHeight, out Vector3 floorNormal);
            Assert.AreEqual(0.002f, floor, Tolerance);
            AssertVector(Vector3.up, floorNormal);
        }

        [Test]
        public void SignedDistance_InAndAroundTheNeck()
        {
            float[] bottle = BottleRadii();
            float neckY = 0.23f;
            Assert.AreEqual(0.012f, LatheMath.RadiusAt(bottle, BottleHeight, neckY), 1e-4f);

            // Inside the neck, 2 mm from its wall (the top is 2 cm away).
            float inside = LatheMath.SignedDistance(new Vector3(0f, neckY, 0.01f), bottle, BottleHeight, out Vector3 n1);
            Assert.AreEqual(0.002f, inside, 1e-4f);
            AssertVector(Vector3.back, n1);

            // Outside the neck at the same height, where the body would still contain it: negative.
            float outside = LatheMath.SignedDistance(new Vector3(0.02f, neckY, 0f), bottle, BottleHeight, out Vector3 n2);
            Assert.AreEqual(-0.008f, outside, 1e-4f);
            AssertVector(Vector3.left, n2);

            // Below the floor.
            float below = LatheMath.SignedDistance(new Vector3(0f, -0.01f, 0f), bottle, BottleHeight, out Vector3 n3);
            Assert.AreEqual(-0.01f, below, 1e-5f);
            AssertVector(Vector3.up, n3);
        }

        [Test]
        public void ClosestPointInside_RespectsProfileAndMargin()
        {
            float[] bottle = BottleRadii();
            Vector3 p = LatheMath.ClosestPointInside(new Vector3(0.05f, 0.24f, 0f), bottle, BottleHeight, 0.002f);
            Assert.AreEqual(0.24f, p.y, Tolerance);
            Assert.AreEqual(0.010f, p.x, 1e-4f);

            Vector3 above = LatheMath.ClosestPointInside(new Vector3(0f, 1f, 0f), bottle, BottleHeight, 0.002f);
            Assert.AreEqual(BottleHeight - 0.002f, above.y, Tolerance);
        }

        [Test]
        public void RandomPointInside_RespectsMargin_AndIsDeterministic()
        {
            float[] bottle = BottleRadii();
            var first = new System.Random(99);
            var second = new System.Random(99);
            for (int i = 0; i < 500; i++)
            {
                Vector3 a = LatheMath.RandomPointInside(bottle, BottleHeight, 0.003f, first);
                Vector3 b = LatheMath.RandomPointInside(bottle, BottleHeight, 0.003f, second);
                Assert.AreEqual(a, b);
                Assert.That(LatheMath.SignedDistance(a, bottle, BottleHeight, out _), Is.GreaterThanOrEqualTo(0.003f - 1e-4f));
            }
        }

        [Test]
        public void LevelRange_UprightAndOnItsSide()
        {
            float[] cup = CupRadii();
            FillMath.LatheLevelRange(cup, CupHeight, Vector3.up, out double low, out double high);
            Assert.AreEqual(0.0, low, 1e-6);
            Assert.AreEqual(CupHeight, high, 1e-6);

            // On its side (world up = local −X): the level runs from −R to +R across the cup.
            Vector3 upLocal = Quaternion.Inverse(Quaternion.Euler(0f, 0f, 90f)) * Vector3.up;
            FillMath.LatheLevelRange(cup, CupHeight, upLocal, out low, out high);
            Assert.AreEqual(-CupRadius, low, 1e-5);
            Assert.AreEqual(CupRadius, high, 1e-5);
        }

        [Test]
        public void LiquidMesh_IsClosed_FacesOutward_AndHoldsTheProfileVolume()
        {
            float[] bottle = BottleRadii();
            Mesh mesh = LatheContainerMesh.CreateLiquidMesh(bottle, BottleHeight);
            try
            {
                MeshAssert.AssertClosed(mesh);
                // A 48-sided polygon has 99.7 % of the circle's area; allow 2 %.
                float expected = LatheMath.Volume(bottle, BottleHeight);
                Assert.AreEqual(expected, MeshAssert.SignedVolume(mesh), 0.02f * expected);
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void GlassMesh_IsClosed_FacesOutward_AndIsOpenAtTheNeck()
        {
            float[] bottle = BottleRadii();
            const float thickness = 0.003f;
            Mesh mesh = LatheContainerMesh.CreateGlassMesh(bottle, BottleHeight, thickness);
            try
            {
                MeshAssert.AssertClosed(mesh);
                Assert.That(MeshAssert.SignedVolume(mesh), Is.GreaterThan(0f), "glass winding faces inward");

                // Nothing may cover the neck opening: no triangle at the top lies inside the neck radius.
                float neck = bottle[bottle.Length - 1];
                Vector3[] vertices = mesh.vertices;
                int[] triangles = mesh.triangles;
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    Vector3 centroid = (vertices[triangles[t]] + vertices[triangles[t + 1]] + vertices[triangles[t + 2]]) / 3f;
                    bool atTop = Mathf.Abs(centroid.y - BottleHeight) < 1e-5f;
                    float radial = new Vector2(centroid.x, centroid.z).magnitude;
                    Assert.IsFalse(atTop && radial < neck - 1e-4f, $"triangle covers the opening at {centroid}");
                }

                Assert.AreEqual(BottleHeight + thickness, mesh.bounds.size.y, 1e-4f);
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        private static float[] CupRadii()
        {
            var radii = new float[LatheProfile.SampleCount];
            for (int i = 0; i < radii.Length; i++)
            {
                radii[i] = CupRadius;
            }

            return radii;
        }

        /// <summary>The bottle profile, built the same way as the Bottle asset.</summary>
        private static float[] BottleRadii()
        {
            var radii = new float[LatheProfile.SampleCount];
            for (int i = 0; i < radii.Length; i++)
            {
                float t = i / (float)(radii.Length - 1);
                float s = Mathf.Clamp01((t - 0.6f) / 0.25f);
                // Body 0.04 m, then a cosine shoulder down to the 0.012 m neck.
                radii[i] = 0.012f + (0.04f - 0.012f) * 0.5f * (1f + Mathf.Cos(Mathf.PI * s));
            }

            return radii;
        }

        private static void AssertVector(Vector3 expected, Vector3 actual)
        {
            Assert.AreEqual(expected.x, actual.x, 1e-4f, "x");
            Assert.AreEqual(expected.y, actual.y, 1e-4f, "y");
            Assert.AreEqual(expected.z, actual.z, 1e-4f, "z");
        }
    }
}
