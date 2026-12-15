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
        // Vegetable-oil-like kinematic viscosity (m²/s).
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
                peak = Mathf.Max(peak, Mathf.Abs(SloshProbe.SlopeX(slosh)));
            }

            Assert.That(peak, Is.GreaterThan(0.05f), "impulse did not tilt the surface");

            start = Time.time;
            while (Time.time - start < 8f)
            {
                yield return null;
            }

            Assert.That(Mathf.Abs(SloshProbe.SlopeX(slosh)), Is.LessThan(0.005f), "surface did not settle");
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
                // The soft clamp keeps the tilt below the 20° default limit.
                Assert.That(Vector3.Angle(Vector3.up, normal), Is.LessThan(20f));
                // And the surface never leaves the default 1.0 × 0.6 × 0.5 m tank: at 80 % fill it may rise at most
                // 0.12 m (to the top) above the rest level anywhere.
                Assert.That(SloshProbe.PeakRise(slosh), Is.LessThanOrEqualTo(0.12f + 1e-5f));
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
                largestShakenSlope = Mathf.Max(largestShakenSlope, Mathf.Abs(SloshProbe.SlopeX(shaken)));
                // Exactly, not approximately: any leak of state between tanks would show up here.
                Assert.AreEqual(0f, SloshProbe.SlopeX(still));
                Assert.AreEqual(0f, SloshProbe.SlopeZ(still));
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

            // Identical impulses; compare the largest slope in the window 1.5–2.5 s after the start.
            float waterLate = 0f;
            float oilLate = 0f;
            float start = Time.time;
            while (Time.time - start < 2.5f)
            {
                yield return null;
                if (Time.time - start > 1.5f)
                {
                    waterLate = Mathf.Max(waterLate, Mathf.Abs(SloshProbe.SlopeX(water)));
                    oilLate = Mathf.Max(oilLate, Mathf.Abs(SloshProbe.SlopeX(oil)));
                }
            }

            Assert.That(oilLate, Is.LessThan(0.5f * waterLate), $"oil {oilLate:F4} vs water {waterLate:F4}");
        }

        [UnityTest]
        public IEnumerator SharpJerk_ExcitesShortWaves_SlowSwayDoesNot()
        {
            // The same total displacement two ways: a 0.12 s jerk and a 1.5 s sway. Only the jerk has enough
            // high-frequency content to excite mode 3 strongly relative to mode 1 (an offline run of the same
            // equations gives peak ratios of about 0.30 and 0.10; a slow sway still carries ~1/9 from the
            // quasi-static shape).
            (LiquidSlosh jerked, ScriptedTankMotion jerk) = CreateTank(new Vector3(-2f, 0f, 0f), SloshMath.WaterKinematicViscosity);
            (LiquidSlosh swayed, ScriptedTankMotion sway) = CreateTank(new Vector3(2f, 0f, 0f), SloshMath.WaterKinematicViscosity);
            jerk.ImpulseDisplacement = new Vector3(0.03f, 0f, 0f);
            jerk.ImpulseDuration = 0.12f;
            sway.ImpulseDisplacement = new Vector3(0.03f, 0f, 0f);
            sway.ImpulseDuration = 1.5f;
            jerk.Play();
            sway.Play();

            // Peak amplitudes over the run (an instantaneous ratio would spike whenever mode 1 crosses zero).
            Vector2 jerkPeaks = Vector2.zero;
            Vector2 swayPeaks = Vector2.zero;
            float start = Time.time;
            while (Time.time - start < 2f)
            {
                yield return null;
                jerkPeaks = Vector2.Max(jerkPeaks, FirstAndThirdMode(jerked));
                swayPeaks = Vector2.Max(swayPeaks, FirstAndThirdMode(swayed));
            }

            float jerkRatio = jerkPeaks.y / jerkPeaks.x;
            float swayRatio = swayPeaks.y / swayPeaks.x;
            Assert.That(jerkRatio, Is.GreaterThan(2f * swayRatio), $"jerk {jerkRatio:F3} vs sway {swayRatio:F3}");
        }

        private static Vector2 FirstAndThirdMode(LiquidSlosh slosh)
        {
            Vector4 modes = slosh.ModeAmplitudesX;
            return new Vector2(Mathf.Abs(modes.x), Mathf.Abs(modes.y));
        }

        [UnityTest]
        public IEnumerator TiltedTank_SloshesOnItsLongerSurface()
        {
            (LiquidSlosh slosh, ScriptedTankMotion motion) =
                CreateTank(Vector3.zero, SloshMath.WaterKinematicViscosity);
            motion.enabled = false;
            slosh.FillLevel01 = 0.5f;
            yield return null;
            Assert.AreEqual(0.5f, slosh.SurfaceFrame.z, 1e-4f, "upright: the surface is the box's own length");

            // Rolled 20°: the level surface through the centre crosses the tilted box over 0.5/cos 20° each way.
            slosh.transform.rotation = Quaternion.Euler(0f, 0f, 20f);
            slosh.GetComponent<TankMotionState>().ResetMotion();
            yield return null;

            float half = slosh.SurfaceFrame.z;
            Assert.AreEqual(0.5f / Mathf.Cos(20f * Mathf.Deg2Rad), half, 1e-3f);
            // Symmetric cut at 50 %: the surface centre stays on the box centre.
            Assert.AreEqual(0f, slosh.SurfaceCentre.x, 1e-4f);
        }

        [UnityTest]
        public IEnumerator TiltingTheTank_KeepsTheLiquidVolume()
        {
            (LiquidSlosh slosh, ScriptedTankMotion motion) =
                CreateTank(Vector3.zero, SloshMath.WaterKinematicViscosity);
            motion.enabled = false;
            yield return null;

            // Upright, 80 % of 1.0 × 0.6 × 0.5 m = 0.24 m³, surface at 0.18 m.
            float volume = slosh.LiquidVolume;
            Assert.AreEqual(0.24f, volume, 1e-5f);
            Assert.AreEqual(0.18f, slosh.SurfacePoint.y, 1e-4f);

            foreach (float roll in new[] { 15f, 30f, 60f })
            {
                slosh.transform.rotation = Quaternion.Euler(0f, 0f, roll);
                slosh.GetComponent<TankMotionState>().ResetMotion();
                yield return null;

                Assert.AreEqual(volume, slosh.LiquidVolume, 1e-6f, $"stored volume changed at {roll}°");
                Assert.AreEqual(volume, PlacedVolume(slosh), 1e-6 * volume, $"volume not kept at {roll}°");
            }
        }

        [UnityTest]
        public IEnumerator ThickLiquid_LeansWithAQuickTilt_ThenFlowsLevel()
        {
            // ν = 0.5 m²/s in the 1 m tank, 0.48 m deep (k = π/m, kh ≈ 1.5): τ = 2νk/g ≈ 0.32 s.
            (LiquidSlosh slosh, ScriptedTankMotion motion) = CreateTank(Vector3.zero, 0.5f);
            motion.enabled = false;
            float previousCapture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 240f;
            try
            {
                yield return null;
                float volume = slosh.LiquidVolume;

                // Rolled 10° within 25 ms: far quicker than τ, so the surface is carried round with the tank.
                for (int i = 1; i <= 6; i++)
                {
                    slosh.transform.rotation = Quaternion.Euler(0f, 0f, 10f * i / 6f);
                    yield return null;
                }

                Assert.That(Vector3.Angle(Vector3.up, slosh.SurfaceNormal), Is.GreaterThan(5f),
                    "the thick liquid should lean with the tank");

                // The lean flows level within 6τ ≈ 2 s; the slosh the tilt started creeps back too (ζ ≈ 2.6, about 1 s).
                float start = Time.time;
                while (Time.time - start < 3f)
                {
                    yield return null;
                }

                Assert.That(Vector3.Angle(Vector3.up, slosh.SurfaceNormal), Is.LessThan(0.5f), "not level after 3 s");
                Assert.AreEqual(volume, slosh.LiquidVolume, 1e-6f);
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
            }
        }

        [UnityTest]
        public IEnumerator SteadyTilt_ThickLiquidLagsBehind_WaterStaysLevel()
        {
            // Both rolled steadily at 10°/s for 1 s. Water levels within microseconds and a steady roll drives no
            // slosh; the thick liquid (τ ≈ 0.32 s, see above) trails the tilt by about rate·τ ≈ 3°.
            (LiquidSlosh water, ScriptedTankMotion waterMotion) =
                CreateTank(new Vector3(-3f, 0f, 0f), SloshMath.WaterKinematicViscosity);
            (LiquidSlosh thick, ScriptedTankMotion thickMotion) = CreateTank(new Vector3(3f, 0f, 0f), 0.5f);
            waterMotion.enabled = false;
            thickMotion.enabled = false;
            float previousCapture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 240f;
            try
            {
                yield return null;
                float start = Time.time;
                while (Time.time - start < 1f)
                {
                    Quaternion roll = Quaternion.Euler(0f, 0f, 10f * (Time.time - start));
                    water.transform.rotation = roll;
                    thick.transform.rotation = roll;
                    yield return null;
                }

                Assert.That(Vector3.Angle(Vector3.up, water.SurfaceNormal), Is.LessThan(0.5f), "water lagged");
                Assert.That(Vector3.Angle(Vector3.up, thick.SurfaceNormal), Is.GreaterThan(1.5f), "no viscous lag");
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
            }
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

            Assert.That(Mathf.Abs(SloshProbe.SlopeX(slosh)), Is.GreaterThan(0f));
            slosh.GetComponent<TankMotionState>().ResetMotion();
            Assert.AreEqual(0f, SloshProbe.SlopeX(slosh));
            Assert.AreEqual(Vector3.up, slosh.SurfaceNormal);
        }

        /// <summary>
        /// The box's volume between the liquid's lowest point and its rest surface, from the published points: it
        /// equals the liquid volume when the level was solved correctly.
        /// </summary>
        private static double PlacedVolume(LiquidSlosh slosh)
        {
            Transform tank = slosh.transform;
            ContainerShape shape = ContainerShape.Box(slosh.GetComponent<BoxTankVolume>().HalfExtents);
            Vector3 upLocal = Quaternion.Inverse(tank.rotation) * Vector3.up;
            return shape.VolumeBelow(upLocal, slosh.SurfacePoint.y - tank.position.y) -
                   shape.VolumeBelow(upLocal, slosh.BottomPoint.y - tank.position.y);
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
