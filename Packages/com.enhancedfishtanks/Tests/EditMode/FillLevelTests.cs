using EnhancedFishtanks.Containers;
using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks volume-preserving fill: exact box and lathe volumes below a level plane, the level solver, and that a
    /// tilted container keeps its liquid volume (cross-checked by Monte Carlo sampling).
    /// </summary>
    public class FillLevelTests
    {
        // Default tank: 1.0 × 0.6 × 0.5 m.
        private static readonly Vector3 HalfExtents = new Vector3(0.5f, 0.3f, 0.25f);

        [Test]
        public void BoxLevelRange_UprightOnItsSideAndTilted()
        {
            FillMath.BoxLevelRange(HalfExtents, Vector3.up, out double low, out double high);
            Assert.AreEqual(-0.3, low, 1e-6);
            Assert.AreEqual(0.3, high, 1e-6);

            FillMath.BoxLevelRange(HalfExtents, UpLocal(Quaternion.Euler(0f, 0f, 90f)), out low, out high);
            Assert.AreEqual(0.5, high, 1e-5);

            // Pitched 30°: the highest corner is h_y·cos30° + h_z·sin30° above the centre.
            FillMath.BoxLevelRange(HalfExtents, UpLocal(Quaternion.Euler(30f, 0f, 0f)), out low, out high);
            Assert.AreEqual(0.3 * Mathf.Cos(30f * Mathf.Deg2Rad) + 0.25 * Mathf.Sin(30f * Mathf.Deg2Rad), high, 1e-5);
        }

        [TestCase(-0.3, 0.0)]
        [TestCase(0.0, 0.15)]
        [TestCase(0.18, 0.24)]
        [TestCase(0.3, 0.3)]
        public void UprightBox_VolumeIsFootprintTimesDepth(double level, double expected)
        {
            // The half extents are single-precision floats, so compare to a relative 1e-6.
            Assert.AreEqual(expected, FillMath.BoxVolumeBelow(HalfExtents, Vector3.up, level), 1e-6 * 0.3 + 1e-9);
        }

        [TestCase(10f, 0f, 0f)]
        [TestCase(0f, 0f, 30f)]
        [TestCase(25f, 40f, 15f)]
        public void HalfFullBox_LevelIsTheCentreAtAnyTilt(float pitch, float yaw, float roll)
        {
            // By symmetry, half the box lies on each side of any plane through its centre.
            Vector3 up = UpLocal(Quaternion.Euler(pitch, yaw, roll));
            double half = 4.0 * HalfExtents.x * HalfExtents.y * HalfExtents.z;
            Assert.AreEqual(0.0, FillMath.SolveBoxLevel(HalfExtents, up, half), 1e-6);
        }

        [Test]
        public void TiltedBox_KeepsItsVolume_AndAgreesWithMonteCarlo()
        {
            // 80 % full, then rolled 30°: the solved level must enclose the same volume.
            Vector3 up = UpLocal(Quaternion.Euler(5f, 0f, 30f));
            double target = 8.0 * HalfExtents.x * HalfExtents.y * HalfExtents.z * 0.8;
            double level = FillMath.SolveBoxLevel(HalfExtents, up, target);
            Assert.AreEqual(target, FillMath.BoxVolumeBelow(HalfExtents, up, level), 1e-9 * target);

            var random = new System.Random(7);
            const int samples = 200000;
            int below = 0;
            for (int i = 0; i < samples; i++)
            {
                var p = new Vector3(Uniform(random, HalfExtents.x), Uniform(random, HalfExtents.y), Uniform(random, HalfExtents.z));
                if (Vector3.Dot(up, p) <= level)
                {
                    below++;
                }
            }

            double estimate = 8.0 * HalfExtents.x * HalfExtents.y * HalfExtents.z * below / samples;
            Assert.AreEqual(target, estimate, 0.01 * target);
        }

        [Test]
        public void EmptyAndFullBox_SitAtTheLowestAndHighestPoints()
        {
            Vector3 up = UpLocal(Quaternion.Euler(20f, 0f, 10f));
            FillMath.BoxLevelRange(HalfExtents, up, out double low, out double high);
            double full = 8.0 * HalfExtents.x * HalfExtents.y * HalfExtents.z;
            // Near a corner the volume changes only with the cube of the distance, so the last micrometres are
            // unresolvable; within 0.1 mm of the lowest/highest point is the meaningful check.
            Assert.AreEqual(low, FillMath.SolveBoxLevel(HalfExtents, up, 0.0), 1e-4);
            Assert.AreEqual(high, FillMath.SolveBoxLevel(HalfExtents, up, full), 1e-4);
        }

        [Test]
        public void PassingThroughUpright_DoesNotMakeTheLevelJump()
        {
            // The level for a 0.01° tilt must match the upright level (no special-case stair-step).
            double target = 8.0 * HalfExtents.x * HalfExtents.y * HalfExtents.z * 0.8;
            double upright = FillMath.SolveBoxLevel(HalfExtents, Vector3.up, target);
            double barely = FillMath.SolveBoxLevel(HalfExtents, UpLocal(Quaternion.Euler(0f, 0f, 0.01f)), target);
            Assert.AreEqual(upright, barely, 1e-4);

            float[] bottle = BottleRadii();
            double liquid = FillMath.LatheVolumeBelow(bottle, 0.25f, Vector3.up, 0.5 * 0.25);
            double latheUpright = FillMath.SolveLatheLevel(bottle, 0.25f, Vector3.up, liquid);
            double latheBarely = FillMath.SolveLatheLevel(bottle, 0.25f, UpLocal(Quaternion.Euler(0f, 0f, 0.01f)), liquid);
            Assert.AreEqual(0.125, latheUpright, 1e-6);
            Assert.AreEqual(latheUpright, latheBarely, 1e-4);
        }

        [Test]
        public void AxisCrossing_IsTheLevelAlongTheAxis_AndFallsBackOnItsSide()
        {
            Assert.AreEqual(0.18f, FillMath.AxisCrossingHeight(0.18, Vector3.up, -0.3f, 0.3f, 0f), 1e-6f);
            // Tilted 30°: the axis meets the level 0.1 at 0.1 / cos 30°.
            Vector3 up = UpLocal(Quaternion.Euler(0f, 0f, 30f));
            Assert.AreEqual(0.1f / Mathf.Cos(30f * Mathf.Deg2Rad), FillMath.AxisCrossingHeight(0.1, up, -0.3f, 0.3f, 0f), 1e-5f);
            // On its side the axis is parallel to the surface: the fallback, clamped.
            Assert.AreEqual(0.05f, FillMath.AxisCrossingHeight(0.1, Vector3.right, 0f, 0.1f, 0.05f), 1e-6f);
        }

        [Test]
        public void BoxChord_IsTheBoxSizeUpright_AndLongerWhenTilted()
        {
            FillMath.BoxChord(HalfExtents, Vector3.zero, Vector3.right, out float forward, out float backward);
            Assert.AreEqual(0.5f, forward, 1e-6f);
            Assert.AreEqual(0.5f, backward, 1e-6f);

            // World horizontal seen from a box rolled 20°: the chord reaches the end walls at 0.5 / cos 20°.
            Vector3 direction = Quaternion.Inverse(Quaternion.Euler(0f, 0f, 20f)) * Vector3.right;
            FillMath.BoxChord(HalfExtents, Vector3.zero, direction, out forward, out backward);
            Assert.AreEqual(0.5f / Mathf.Cos(20f * Mathf.Deg2Rad), forward, 1e-5f);
            Assert.AreEqual(forward, backward, 1e-5f);

            // Off-centre, near the top: the top face cuts the chord short on the rising side.
            FillMath.BoxChord(HalfExtents, new Vector3(0f, 0.25f, 0f), direction, out forward, out backward);
            Assert.That(Mathf.Min(forward, backward), Is.LessThan(0.5f));
            Assert.That(Mathf.Max(forward, backward), Is.EqualTo(0.5f / Mathf.Cos(20f * Mathf.Deg2Rad)).Within(1e-5f));
        }

        [Test]
        public void CylinderHalfChord_IsTheRadiusAcross_AndRadiusOverCosAlongTheTilt()
        {
            Assert.AreEqual(0.04f, FillMath.CylinderHalfChord(0.04f, Vector3.right), 1e-6f);
            Vector3 alongTilt = Quaternion.Inverse(Quaternion.Euler(0f, 0f, 40f)) * Vector3.right;
            Assert.AreEqual(0.04f / Mathf.Cos(40f * Mathf.Deg2Rad), FillMath.CylinderHalfChord(0.04f, alongTilt), 1e-5f);
        }

        [Test]
        public void SegmentIntegral_IsTheAntiderivativeOfTheSegmentArea()
        {
            const double radius = 0.04;
            foreach ((double s0, double s1) in new[] { (-0.05, 0.05), (-0.02, 0.03), (0.01, 0.039) })
            {
                const int steps = 20000;
                double numeric = 0.0;
                for (int i = 0; i < steps; i++)
                {
                    numeric += FillMath.SegmentArea(radius, s0 + (i + 0.5) * (s1 - s0) / steps) * (s1 - s0) / steps;
                }

                Assert.AreEqual(numeric, FillMath.SegmentIntegral(radius, s1) - FillMath.SegmentIntegral(radius, s0),
                    1e-10);
            }
        }

        [Test]
        public void UprightLathe_FullVolumeMatchesTheProfile()
        {
            float[] bottle = BottleRadii();
            double full = FillMath.LatheVolumeBelow(bottle, 0.25f, Vector3.up, 0.25);
            float frusta = LatheMath.Volume(bottle, 0.25f);
            Assert.AreEqual(frusta, full, 0.005 * frusta);
        }

        [Test]
        public void BottleOnItsSide_KeepsItsVolume_AndAgreesWithMonteCarlo()
        {
            float[] bottle = BottleRadii();
            const float height = 0.25f;
            double liquid = FillMath.LatheVolumeBelow(bottle, height, Vector3.up, 0.5 * height);

            Vector3 up = UpLocal(Quaternion.Euler(0f, 0f, 80f));
            double level = FillMath.SolveLatheLevel(bottle, height, up, liquid);
            Assert.AreEqual(liquid, FillMath.LatheVolumeBelow(bottle, height, up, level), 1e-6 * liquid);

            // Monte Carlo over the bounding cylinder: count points inside the bottle and below the level.
            var random = new System.Random(11);
            const int samples = 300000;
            int below = 0;
            float maxRadius = LatheMath.MaxRadius(bottle);
            for (int i = 0; i < samples; i++)
            {
                var p = new Vector3(Uniform(random, maxRadius), (float)(random.NextDouble() * height), Uniform(random, maxRadius));
                bool inside = new Vector2(p.x, p.z).magnitude <= LatheMath.RadiusAt(bottle, height, p.y);
                if (inside && Vector3.Dot(up, p) <= level)
                {
                    below++;
                }
            }

            double box = 4.0 * maxRadius * maxRadius * height;
            Assert.AreEqual(liquid, box * below / samples, 0.015 * liquid);
        }

        private static Vector3 UpLocal(Quaternion rotation)
        {
            return Quaternion.Inverse(rotation) * Vector3.up;
        }

        private static float Uniform(System.Random random, float half)
        {
            return (float)((random.NextDouble() * 2.0 - 1.0) * half);
        }

        /// <summary>The bottle profile, built the same way as the Bottle asset.</summary>
        private static float[] BottleRadii()
        {
            var radii = new float[LatheProfile.SampleCount];
            for (int i = 0; i < radii.Length; i++)
            {
                float t = i / (float)(radii.Length - 1);
                float s = Mathf.Clamp01((t - 0.6f) / 0.25f);
                radii[i] = 0.012f + (0.04f - 0.012f) * 0.5f * (1f + Mathf.Cos(Mathf.PI * s));
            }

            return radii;
        }
    }
}
