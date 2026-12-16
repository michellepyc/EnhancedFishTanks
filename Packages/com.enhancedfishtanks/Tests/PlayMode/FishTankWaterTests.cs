using System.Collections;
using System.Collections.Generic;
using EnhancedFishtanks.Liquid;
using EnhancedFishtanks.Tank;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks the fish-facing helper on a code-built tank (1.0 × 0.6 × 0.5 m, 80 % full, so the still surface is at
    /// local y = 0.18): depth, underwater test, keep-inside clamping with velocity bounce, steering directions and
    /// spawn points, upright and tilted, and the accessors to the tank's motion and liquid.
    /// </summary>
    public class FishTankWaterTests
    {
        private const float SurfaceY = 0.18f;
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
            {
                Object.Destroy(o);
            }

            _created.Clear();
        }

        [UnityTest]
        public IEnumerator Depth_And_Underwater_FollowTheSurface()
        {
            FishTankWater water = CreateTank(Quaternion.identity);
            yield return null;

            Assert.AreEqual(SurfaceY, water.DepthBelowSurface(Vector3.zero), 1e-3f);
            Assert.AreEqual(-0.07f, water.DepthBelowSurface(new Vector3(0f, 0.25f, 0f)), 1e-3f);
            Assert.IsTrue(water.IsUnderwater(Vector3.zero, 0.05f));
            Assert.IsFalse(water.IsUnderwater(new Vector3(0f, 0.25f, 0f)), "above the surface");
            Assert.IsFalse(water.IsUnderwater(new Vector3(0.7f, 0f, 0f)), "outside the walls");
            Assert.AreEqual(new Vector3(1f, 0.6f, 0.5f), water.InnerBounds.size);
        }

        [UnityTest]
        public IEnumerator KeepInside_ClampsToWallsAndSurface_AndBouncesTheVelocity()
        {
            FishTankWater water = CreateTank(Quaternion.identity);
            yield return null;

            // Past the +x wall and above the surface, swimming out and up.
            var position = new Vector3(0.7f, 0.29f, 0f);
            var velocity = new Vector3(0.1f, 0.05f, 0f);
            Assert.IsTrue(water.KeepInside(ref position, ref velocity, 0.02f));
            Assert.That(position.x, Is.LessThanOrEqualTo(0.48f + 1e-4f));
            Assert.That(position.y, Is.LessThanOrEqualTo(SurfaceY - 0.02f + 1e-4f), "must end up below the surface");
            Assert.That(velocity.x, Is.LessThan(0f), "bounced off the wall");
            Assert.That(velocity.y, Is.LessThan(0f), "bounced off the surface");
            Assert.IsTrue(water.IsUnderwater(position));

            // A fish already well inside is left alone.
            var inside = new Vector3(0.1f, 0f, 0.05f);
            var swim = new Vector3(0.05f, 0f, 0f);
            Assert.IsFalse(water.KeepInside(ref inside, ref swim, 0.02f));
            Assert.AreEqual(new Vector3(0.1f, 0f, 0.05f), inside);
        }

        [UnityTest]
        public IEnumerator KeepInside_WithSeparateMargins_FloatsNearTheSurface_ClearOfTheWalls()
        {
            FishTankWater water = CreateTank(Quaternion.identity);
            yield return null;

            // An ice cube pressed against the +x wall and above the surface: 4 cm from the glass, 5 mm under the top.
            var position = new Vector3(0.5f, 0.25f, 0f);
            var velocity = Vector3.up;
            Assert.IsTrue(water.KeepInside(ref position, ref velocity, 0.04f, 0.005f));
            Assert.AreEqual(0.46f, position.x, 1e-4f, "kept the wall margin");
            Assert.AreEqual(SurfaceY - 0.005f, position.y, 1e-4f, "kept only the small surface margin");
        }

        [UnityTest]
        public IEnumerator RandomPointUnderwater_WithSeparateMargins_KeepsBoth()
        {
            FishTankWater water = CreateTank(Quaternion.identity);
            yield return null;

            var random = new System.Random(7);
            for (int i = 0; i < 200; i++)
            {
                Vector3 point = water.RandomPointUnderwater(0.08f, 0.005f, random);
                Vector3 world = water.transform.TransformPoint(point);
                Assert.That(water.Volume.SignedDistanceToWall(world, out _), Is.GreaterThanOrEqualTo(0.08f - 1e-4f),
                    $"spawn point {point} too close to the glass");
                Assert.IsTrue(water.IsUnderwater(point, 0.005f), $"spawn point {point} not under water");
            }
        }

        [UnityTest]
        public IEnumerator KeepInside_WithTooLittleLiquid_KeepsTheFishInsideTheWalls()
        {
            FishTankWater water = CreateTank(Quaternion.identity);
            water.FillLevel01 = 0.01f; // 6 mm of water in the 0.6 m tall tank: too shallow for a 2 cm margin
            yield return null;
            yield return null;

            Vector3 position = new Vector3(0.1f, -0.25f, 0f);
            Vector3 velocity = Vector3.up;
            water.KeepInside(ref position, ref velocity, 0.02f);

            Vector3 world = water.transform.TransformPoint(position);
            Assert.That(water.Volume.SignedDistanceToWall(world, out _), Is.GreaterThanOrEqualTo(0.02f - 1e-4f),
                "the surface pushed the fish out through the floor");
        }

        [UnityTest]
        public IEnumerator AvoidanceSteering_PushesAwayFromTheNearestBoundary()
        {
            FishTankWater water = CreateTank(Quaternion.identity);
            yield return null;

            Assert.That(water.AvoidanceSteering(new Vector3(0f, SurfaceY - 0.02f, 0f), 0.1f, 1f).y, Is.LessThan(0f), "down from the surface");
            Assert.That(water.AvoidanceSteering(new Vector3(0.45f, 0f, 0f), 0.1f, 1f).x, Is.LessThan(0f), "in from the +x wall");
            Assert.AreEqual(Vector3.zero, water.AvoidanceSteering(Vector3.zero, 0.1f, 1f), "nothing near the centre");
        }

        [UnityTest]
        public IEnumerator RandomPointUnderwater_IsAlwaysInTheWater()
        {
            FishTankWater water = CreateTank(Quaternion.identity);
            yield return null;

            var random = new System.Random(5);
            for (int i = 0; i < 200; i++)
            {
                Vector3 point = water.RandomPointUnderwater(0.03f, random);
                Assert.IsTrue(water.IsUnderwater(point, 0.03f), $"spawn point {point} not under water");
            }
        }

        [UnityTest]
        public IEnumerator TiltedTank_StillMeasuresDepthStraightUp()
        {
            // Rolled 30°: the water stays level in the world, so a local point's depth is measured along world up.
            FishTankWater water = CreateTank(Quaternion.Euler(0f, 0f, 30f));
            yield return null;
            yield return null;

            Vector3 local = new Vector3(0.2f, 0f, 0f);
            Vector3 world = water.transform.TransformPoint(local);
            var slosh = water.GetComponent<LiquidSlosh>();
            Assert.AreEqual(slosh.SurfacePoint.y - world.y, water.DepthBelowSurface(local), 2e-3f);

            var position = new Vector3(0f, 0.29f, 0f);
            var velocity = Vector3.up;
            water.KeepInside(ref position, ref velocity, 0.02f);
            Assert.IsTrue(water.IsUnderwater(position), "a clamped fish must be under water in a tilted tank too");
        }

        [UnityTest]
        public IEnumerator Accessors_ReachTheWholeTank_AndChangeTheLiquid()
        {
            FishTankWater water = CreateTank(Quaternion.identity, activate: false);
            // Found on first use, so a script's Awake can ask before the helper's own Awake has run.
            Assert.AreSame(water.GetComponent<TankMotionState>(), water.Motion);
            water.gameObject.SetActive(true);
            Assert.AreSame(water.GetComponent<LiquidSlosh>(), water.Liquid);
            Assert.AreSame(water.Liquid, water.Surface);
            Assert.AreSame(water.GetComponent<BoxTankVolume>(), water.Volume);
            yield return null;

            // The 1.0 × 0.6 × 0.5 m tank holds 0.3 m³; 80 % full.
            Assert.AreEqual(0.8f, water.FillLevel01, 1e-6f);
            Assert.AreEqual(0.3f, water.MaximumVolume, 1e-6f);
            Assert.AreEqual(0.24f, water.LiquidVolume, 1e-6f);

            // Half full: the surface moves down to the centre at the next update.
            water.FillLevel01 = 0.5f;
            Assert.AreEqual(0.15f, water.LiquidVolume, 1e-6f);
            yield return null;
            Assert.AreEqual(0f, water.DepthBelowSurface(Vector3.zero), 1e-3f);

            Assert.AreEqual(0.15f, water.AddLiquid(0.2f), 1e-6f, "only up to full");
            Assert.AreEqual(1f, water.FillLevel01, 1e-6f);
            Assert.AreEqual(0.3f, water.RemoveLiquid(0.5f), 1e-6f, "only down to empty");
            Assert.AreEqual(0f, water.FillLevel01, 1e-6f);
        }

        private FishTankWater CreateTank(Quaternion rotation, bool activate = true)
        {
            // Built inactive so every component is present before Awake runs.
            var tank = new GameObject("FishTank");
            tank.SetActive(false);
            tank.transform.rotation = rotation;
            _created.Add(tank);
            tank.AddComponent<BoxTankVolume>();
            var slosh = tank.AddComponent<LiquidSlosh>();
            slosh.FillLevel01 = 0.8f;
            var water = tank.AddComponent<FishTankWater>();
            tank.SetActive(activate);
            return water;
        }
    }
}
