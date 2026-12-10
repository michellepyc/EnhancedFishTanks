using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks container openings: box face openings, the lowest spill point of tilted circular and rectangular
    /// openings, spill widths, weir and orifice flows, the viscosity factor, and the through-the-opening test.
    /// </summary>
    public class OpeningMathTests
    {
        private static readonly Vector3 Half = new Vector3(0.5f, 0.3f, 0.25f);

        [Test]
        public void BoxOpenings_FollowTheFaceFlags()
        {
            const BoxFaces faces = BoxFaces.Top | BoxFaces.PositiveX;
            Assert.AreEqual(2, OpeningMath.FaceCount(faces));
            ContainerOpening top = OpeningMath.BoxOpening(Half, faces, 0);
            ContainerOpening side = OpeningMath.BoxOpening(Half, faces, 1);
            Assert.AreEqual(Vector3.up, top.Normal);
            Assert.AreEqual(new Vector3(0f, 0.3f, 0f), top.Centre);
            Assert.AreEqual(Vector3.right, side.Normal);
            Assert.AreEqual(4f * 0.3f * 0.25f, side.Area, 1e-6f);
        }

        [Test]
        public void LowestEdgePoint_IsTheDownhillRim()
        {
            // A cup's mouth (radius 4 cm at 10 cm) with the cup rolled 70°: the lowest rim point along world up.
            ContainerOpening mouth = ContainerOpening.Circle(new Vector3(0f, 0.1f, 0f), Vector3.up, Vector3.right,
                Vector3.forward, 0.04f);
            Vector3 up = Quaternion.Inverse(Quaternion.Euler(0f, 0f, 70f)) * Vector3.up;
            Vector3 lowest = OpeningMath.LowestEdgePoint(mouth, up);
            Assert.AreEqual(0.04f, Vector3.Distance(lowest, mouth.Centre), 1e-5f, "must lie on the rim");
            for (int i = 0; i < 64; i++)
            {
                float a = 2f * Mathf.PI * i / 64f;
                Vector3 rim = mouth.Centre + 0.04f * new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Assert.That(Vector3.Dot(lowest, up), Is.LessThanOrEqualTo(Vector3.Dot(rim, up) + 1e-6f));
            }

            // The tank's open top tilted about Z: the lowest edge is the whole −X or +X edge; its middle is returned.
            ContainerOpening top = OpeningMath.BoxFaceOpening(Half, BoxFaces.Top);
            Vector3 tilted = Quaternion.Inverse(Quaternion.Euler(0f, 0f, 20f)) * Vector3.up;
            Vector3 edge = OpeningMath.LowestEdgePoint(top, tilted);
            Assert.AreEqual(0.5f, Mathf.Abs(edge.x), 1e-5f);
            Assert.AreEqual(0f, edge.z, 1e-5f);
            Assert.AreEqual(2f * 0.25f, OpeningMath.SpillWidth(top, tilted, 0.01f), 1e-5f, "spills over the whole Z edge");
        }

        [Test]
        public void SpillWidth_OfACircle_GrowsWithTheHead_UpToTheDiameter()
        {
            ContainerOpening mouth = ContainerOpening.Circle(Vector3.zero, Vector3.up, Vector3.right, Vector3.forward, 0.04f);
            Vector3 onItsSide = Quaternion.Inverse(Quaternion.Euler(0f, 0f, 90f)) * Vector3.up;
            Assert.AreEqual(0f, OpeningMath.SpillWidth(mouth, onItsSide, 0f));
            float shallow = OpeningMath.SpillWidth(mouth, onItsSide, 0.005f);
            float half = OpeningMath.SpillWidth(mouth, onItsSide, 0.04f);
            Assert.That(shallow, Is.GreaterThan(0f).And.LessThan(half));
            Assert.AreEqual(0.08f, half, 1e-4f, "at the centre line the chord is the diameter");
            Assert.AreEqual(0.08f, OpeningMath.SpillWidth(mouth, onItsSide, 0.07f), 1e-4f, "deeper, still the diameter");
            Assert.AreEqual(0.08f, OpeningMath.SpillWidth(mouth, onItsSide, 1f), 1e-4f, "fully under the surface");
        }

        [Test]
        public void RimPoints_GoAroundTheEdge()
        {
            ContainerOpening mouth = ContainerOpening.Circle(Vector3.zero, Vector3.up, Vector3.right, Vector3.forward, 0.04f);
            Assert.AreEqual(2f * Mathf.PI * 0.04f, OpeningMath.Perimeter(mouth), 1e-6f);
            Assert.That(Vector3.Distance(new Vector3(0.04f, 0f, 0f), OpeningMath.RimPoint(mouth, 0f)), Is.LessThan(1e-6f));
            Assert.That(Vector3.Distance(new Vector3(0f, 0f, 0.04f), OpeningMath.RimPoint(mouth, 0.25f)), Is.LessThan(1e-6f));

            ContainerOpening top = OpeningMath.BoxFaceOpening(Half, BoxFaces.Top);
            Assert.AreEqual(4f * (0.5f + 0.25f), OpeningMath.Perimeter(top), 1e-6f);
            for (int i = 0; i < 40; i++)
            {
                Vector3 p = OpeningMath.RimPoint(top, i / 40f) - top.Centre;
                bool onEdge = Mathf.Abs(Mathf.Abs(p.x) - 0.5f) < 1e-5f || Mathf.Abs(Mathf.Abs(p.z) - 0.25f) < 1e-5f;
                Assert.IsTrue(onEdge, $"{p} is not on the rectangle's edge");
                Assert.That(Mathf.Abs(p.x), Is.LessThanOrEqualTo(0.5f + 1e-5f));
                Assert.That(Mathf.Abs(p.z), Is.LessThanOrEqualTo(0.25f + 1e-5f));
            }
        }

        [Test]
        public void WeirAndOrificeFlows_MatchTheHydraulicsFormulas()
        {
            // Q = 0.62 · ⅔ · 0.1 m · √(2g) · (0.01 m)^1.5
            float weir = 0.62f * (2f / 3f) * 0.1f * Mathf.Sqrt(2f * SloshMath.Gravity) * Mathf.Pow(0.01f, 1.5f);
            Assert.AreEqual(weir, OpeningMath.WeirFlow(0.01f, 0.1f), 1e-9f);
            Assert.AreEqual(0f, OpeningMath.WeirFlow(-0.01f, 0.1f));
            // Q = 0.62 · 1 cm² · √(2g · 0.1 m)
            Assert.AreEqual(0.62f * 1e-4f * Mathf.Sqrt(2f * SloshMath.Gravity * 0.1f), OpeningMath.OrificeFlow(1e-4f, 0.1f), 1e-9f);
        }

        [Test]
        public void PourRate_IsTheWeirOverAnEdge_TheHalvedOrificeWhenSubmerged_AndSlowerWhenViscous()
        {
            ContainerOpening neck = ContainerOpening.Circle(Vector3.zero, Vector3.up, Vector3.right, Vector3.forward, 0.012f);
            Vector3 onItsSide = Quaternion.Inverse(Quaternion.Euler(0f, 0f, 90f)) * Vector3.up;
            const float water = 1e-6f;
            float weir = Mathf.Min(OpeningMath.WeirFlow(0.005f, OpeningMath.SpillWidth(neck, onItsSide, 0.005f)),
                OpeningMath.OrificeFlow(neck.Area, 0.005f));
            Assert.AreEqual(weir * OpeningMath.ViscousPourFactor(water),
                OpeningMath.PourRate(neck, onItsSide, 0.005f, false, 0f, water), 1e-10f);

            float glug = 0.5f * Mathf.Min(OpeningMath.OrificeFlow(neck.Area, 0.1f), OpeningMath.OrificeFlow(neck.Area, 0.11f));
            Assert.AreEqual(glug * OpeningMath.ViscousPourFactor(water),
                OpeningMath.PourRate(neck, -Vector3.up, 0.11f, true, 0.1f, water), 1e-10f);

            Assert.AreEqual(0f, OpeningMath.PourRate(neck, onItsSide, 0f, false, 0f, water));
            Assert.That(OpeningMath.PourRate(neck, onItsSide, 0.005f, false, 0f, 2e-3f),
                Is.LessThan(0.1f * OpeningMath.PourRate(neck, onItsSide, 0.005f, false, 0f, water)), "honey trickles");
        }

        [Test]
        public void ViscousPourFactor_LetsWaterPour_AndHoneyTrickle()
        {
            Assert.That(OpeningMath.ViscousPourFactor(1e-6f), Is.GreaterThan(0.99f));
            Assert.That(OpeningMath.ViscousPourFactor(9e-5f), Is.GreaterThan(0.6f));
            Assert.That(OpeningMath.ViscousPourFactor(2e-3f), Is.LessThan(0.1f));
        }

        [Test]
        public void CrossesOpening_OnlyThroughTheOpening()
        {
            ContainerOpening top = OpeningMath.BoxFaceOpening(Half, BoxFaces.Top);
            Assert.IsTrue(OpeningMath.CrossesOpening(top, new Vector3(0.1f, 0.25f, 0f), new Vector3(0.1f, 0.35f, 0f)));
            Assert.IsTrue(OpeningMath.CrossesOpening(top, new Vector3(0.1f, 0.35f, 0f), new Vector3(0.1f, 0.25f, 0f)), "in as well as out");
            Assert.IsFalse(OpeningMath.CrossesOpening(top, new Vector3(0.7f, 0.25f, 0f), new Vector3(0.7f, 0.35f, 0f)), "beside the opening");
            Assert.IsFalse(OpeningMath.CrossesOpening(top, new Vector3(0.1f, 0.1f, 0f), new Vector3(0.2f, 0.2f, 0f)), "does not reach the plane");
            ContainerOpening neck = ContainerOpening.Circle(new Vector3(0f, 0.25f, 0f), Vector3.up, Vector3.right, Vector3.forward, 0.012f);
            Assert.IsFalse(OpeningMath.CrossesOpening(neck, new Vector3(0.03f, 0.24f, 0f), new Vector3(0.03f, 0.26f, 0f)), "outside the neck");
        }
    }
}
