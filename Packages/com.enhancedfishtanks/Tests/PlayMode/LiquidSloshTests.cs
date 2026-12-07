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
    /// Drives code-built tanks with <see cref="ScriptedTankMotion"/> and checks the slosh response end to end:
    /// an impulse tilts the surface and it settles, hard noise never produces NaN, and shaking one tank leaves
    /// another exactly at rest (no shared state).
    /// </summary>
    public class LiquidSloshTests
    {
        // Oil-like viscosity: ζ ≈ 0.285, so the impulse response settles within a few seconds of test time.
        private const float OilViscosity = 9e-5f;

        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _created)
            {
                Object.Destroy(go);
            }

            _created.Clear();
        }

        [UnityTest]
        public IEnumerator Impulse_TiltsSurface_ThenSettles()
        {
            (LiquidSlosh slosh, ScriptedTankMotion motion) = CreateTank(Vector3.zero, OilViscosity);
            motion.Mode = ScriptedTankMotion.MotionMode.Impulse;
            motion.Play();

            float peak = 0f;
            float start = Time.time;
            while (Time.time - start < 0.5f)
            {
                yield return null;
                peak = Mathf.Max(peak, Mathf.Abs(slosh.SlopeX));
            }

            Assert.That(peak, Is.GreaterThan(0.05f), "impulse did not tilt the surface");

            start = Time.time;
            while (Time.time - start < 8f)
            {
                yield return null;
            }

            Assert.That(Mathf.Abs(slosh.SlopeX), Is.LessThan(0.005f), "surface did not settle");
            Assert.That(Vector3.Angle(Vector3.up, slosh.SurfaceNormal), Is.LessThan(0.3f));
        }

        [UnityTest]
        public IEnumerator HardNoiseShaking_NeverProducesNaN()
        {
            (LiquidSlosh slosh, ScriptedTankMotion motion) =
                CreateTank(Vector3.zero, SloshMath.WaterKinematicViscosity);
            motion.Mode = ScriptedTankMotion.MotionMode.Noise;
            motion.Amplitude = new Vector3(0.3f, 0.2f, 0.3f);
            motion.Frequency = new Vector3(4f, 3f, 5f);
            motion.Play();

            float start = Time.time;
            while (Time.time - start < 10f)
            {
                yield return null;
                Vector3 normal = slosh.SurfaceNormal;
                Assert.IsTrue(MotionMath.IsFinite(normal) && MotionMath.IsFinite(slosh.SurfacePoint), "NaN surface");
                Assert.IsTrue(float.IsFinite(slosh.SlopeX) && float.IsFinite(slosh.SlopeZ), "NaN slope");
                // The soft clamp keeps the tilt below the 20° default limit.
                Assert.That(Vector3.Angle(Vector3.up, normal), Is.LessThan(20f));
                // And the surface never leaves the default 1.0 × 0.6 × 0.5 m tank: at 80 % fill the highest corner
                // may rise at most 0.12 m (to the top) above the mean level.
                float rise = Mathf.Abs(slosh.SlopeX) * 0.5f + Mathf.Abs(slosh.SlopeZ) * 0.25f;
                Assert.That(rise, Is.LessThanOrEqualTo(0.12f + 1e-5f));
            }
        }

        [UnityTest]
        public IEnumerator ShakingOneTank_LeavesAnotherExactlyAtRest()
        {
            (LiquidSlosh shaken, ScriptedTankMotion motion) =
                CreateTank(new Vector3(-2f, 0f, 0f), SloshMath.WaterKinematicViscosity);
            (LiquidSlosh still, ScriptedTankMotion stillMotion) =
                CreateTank(new Vector3(2f, 0f, 0f), SloshMath.WaterKinematicViscosity);
            stillMotion.enabled = false;

            motion.Mode = ScriptedTankMotion.MotionMode.Noise;
            motion.Amplitude = new Vector3(0.2f, 0f, 0.2f);
            motion.Frequency = new Vector3(3f, 0f, 4f);
            motion.Play();

            float largestShakenSlope = 0f;
            float start = Time.time;
            while (Time.time - start < 2f)
            {
                yield return null;
                largestShakenSlope = Mathf.Max(largestShakenSlope, Mathf.Abs(shaken.SlopeX));
                // Exactly, not approximately: any leak of state between tanks would show up here.
                Assert.AreEqual(0f, still.SlopeX);
                Assert.AreEqual(0f, still.SlopeZ);
                Assert.AreEqual(Vector3.up, still.SurfaceNormal);
            }

            Assert.That(largestShakenSlope, Is.GreaterThan(0.01f), "the shaken tank did not slosh");
        }

        [UnityTest]
        public IEnumerator Oil_SettlesFasterThanWater_InASmallContainer()
        {
            // Viscous damping only differs strongly between liquids in small containers (in a 1 m tank water and oil
            // are both lightly damped), so this compares two 8 cm cubes, the size of a cup.
            var cupSize = new Vector3(0.08f, 0.08f, 0.08f);
            (LiquidSlosh water, ScriptedTankMotion waterMotion) =
                CreateTank(new Vector3(-2f, 0f, 0f), SloshMath.WaterKinematicViscosity, cupSize);
            (LiquidSlosh oil, ScriptedTankMotion oilMotion) = CreateTank(new Vector3(2f, 0f, 0f), OilViscosity, cupSize);
            waterMotion.ImpulseDisplacement = new Vector3(0.03f, 0f, 0f);
            oilMotion.ImpulseDisplacement = new Vector3(0.03f, 0f, 0f);
            waterMotion.Play();
            oilMotion.Play();

            Assert.That(oil.ViscousDampingRatioX, Is.GreaterThan(5f * water.ViscousDampingRatioX));

            // Identical impulses; compare the largest slope in the window 1.5–2.5 s after the start.
            float waterLate = 0f;
            float oilLate = 0f;
            float start = Time.time;
            while (Time.time - start < 2.5f)
            {
                yield return null;
                if (Time.time - start > 1.5f)
                {
                    waterLate = Mathf.Max(waterLate, Mathf.Abs(water.SlopeX));
                    oilLate = Mathf.Max(oilLate, Mathf.Abs(oil.SlopeX));
                }
            }

            Assert.That(oilLate, Is.LessThan(0.5f * waterLate), $"oil {oilLate:F4} vs water {waterLate:F4}");
        }

        [UnityTest]
        public IEnumerator MotionReset_ResetsSlosh()
        {
            (LiquidSlosh slosh, ScriptedTankMotion motion) =
                CreateTank(Vector3.zero, SloshMath.WaterKinematicViscosity);
            motion.Mode = ScriptedTankMotion.MotionMode.Impulse;
            motion.Play();

            float start = Time.time;
            while (Time.time - start < 0.4f)
            {
                yield return null;
            }

            Assert.That(Mathf.Abs(slosh.SlopeX), Is.GreaterThan(0f));
            slosh.GetComponent<TankMotionState>().ResetMotion();
            Assert.AreEqual(0f, slosh.SlopeX);
            Assert.AreEqual(Vector3.up, slosh.SurfaceNormal);
        }

        private (LiquidSlosh, ScriptedTankMotion) CreateTank(Vector3 position, float viscosity,
            Vector3? innerSize = null)
        {
            // Built inactive so the configuration is complete before Awake/OnEnable run.
            var tank = new GameObject("SloshTestTank");
            tank.SetActive(false);
            tank.transform.position = position;
            _created.Add(tank);

            var motion = tank.AddComponent<ScriptedTankMotion>();
            motion.Mode = ScriptedTankMotion.MotionMode.Impulse;
            tank.AddComponent<TankMotionState>();
            var volume = tank.AddComponent<BoxTankVolume>();
            if (innerSize.HasValue)
            {
                volume.InnerSize = innerSize.Value;
            }
            var slosh = tank.AddComponent<LiquidSlosh>();
            slosh.KinematicViscosity = viscosity;

            tank.SetActive(true);
            // Played explicitly by each test, after it has chosen the mode.
            motion.Stop(returnToBasePose: false);
            return (slosh, motion);
        }
    }
}
