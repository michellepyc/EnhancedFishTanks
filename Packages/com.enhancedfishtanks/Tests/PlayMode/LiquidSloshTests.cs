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
                // And the surface never leaves the default 1.0 × 0.6 × 0.5 m tank: at 80 % fill it may rise at most
                // 0.12 m (to the top) above the rest level anywhere.
                Assert.That(slosh.PeakSurfaceRise, Is.LessThanOrEqualTo(0.12f + 1e-5f));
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
        public IEnumerator LiftingTheTank_StiffensTheSlosh()
        {
            (LiquidSlosh slosh, ScriptedTankMotion motion) =
                CreateTank(Vector3.zero, SloshMath.WaterKinematicViscosity);
            motion.enabled = false;
            float restFrequency = slosh.NaturalFrequencyX;

            // y(t) = ½·a·t² upwards with a = 5 m/s², driven before the motion is measured (as the drag controller
            // would): the liquid feels g + a.
            const float lift = 5f;
            var driver = slosh.gameObject.AddComponent<UpwardDriver>();
            driver.Acceleration = lift;
            float start = Time.time;
            while (Time.time - start < 0.6f)
            {
                yield return null;
            }

            float expected = restFrequency * Mathf.Sqrt((SloshMath.Gravity + lift) / SloshMath.Gravity);
            Assert.AreEqual(SloshMath.Gravity + lift, slosh.EffectiveGravity, 0.05f * lift);
            Assert.AreEqual(expected, slosh.NaturalFrequencyX, 0.02f * expected);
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

        /// <summary>Moves its transform upwards with constant acceleration, before motion is measured.</summary>
        [DefaultExecutionOrder(-300)]
        private sealed class UpwardDriver : MonoBehaviour
        {
            public float Acceleration;
            private float _elapsed;
            private Vector3 _start;

            private void Start()
            {
                _start = transform.position;
            }

            private void Update()
            {
                _elapsed += Time.deltaTime;
                transform.position = _start + Vector3.up * (0.5f * Acceleration * _elapsed * _elapsed);
            }
        }

        [UnityTest]
        public IEnumerator VerticalShaking_GrowsFaradayWavesOnlyAboveThreshold()
        {
            // A fixed 1/60 s clock makes the run deterministic and fast (and immune to editor stalls).
            float previousCapture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            try
            {
                (LiquidSlosh strong, ScriptedTankMotion strongMotion) =
                    CreateTank(new Vector3(-2f, 0f, 0f), SloshMath.WaterKinematicViscosity);
                (LiquidSlosh weak, ScriptedTankMotion weakMotion) =
                    CreateTank(new Vector3(2f, 0f, 0f), SloshMath.WaterKinematicViscosity);
                // Pure parametric physics: switch off the phenomenological vertical response.
                strong.VerticalResponse = 0f;
                weak.VerticalResponse = 0f;

                // Shake straight up and down at twice the first mode's frequency (Ω = 2ω₁ ≈ 10.6 rad/s).
                // 4 cm gives a = AΩ² ≈ 4.5 m/s² (ε ≈ 0.46, well above 4ζ ≈ 0.2); 1 cm gives ε ≈ 0.11 (below).
                float shakeFrequency = 2f * strong.NaturalFrequencyX / (2f * Mathf.PI);
                foreach ((ScriptedTankMotion motion, float amplitude) in new[] { (strongMotion, 0.04f), (weakMotion, 0.01f) })
                {
                    motion.Mode = ScriptedTankMotion.MotionMode.Sine;
                    motion.Amplitude = new Vector3(0f, amplitude, 0f);
                    motion.Frequency = new Vector3(0f, shakeFrequency, 0f);
                    motion.Play();
                }

                float strongPeak = 0f;
                float weakPeak = 0f;
                for (int frame = 0; frame < 60 * 25; frame++)
                {
                    yield return null;
                    strongPeak = Mathf.Max(strongPeak, Mathf.Abs(strong.ModeAmplitudesX.x));
                    weakPeak = Mathf.Max(weakPeak, Mathf.Abs(weak.ModeAmplitudesX.x));
                }

                Assert.That(strongPeak, Is.GreaterThan(0.003f), $"no Faraday growth ({strongPeak:F5} m)");
                Assert.That(weakPeak, Is.LessThan(0.0005f), $"grew below threshold ({weakPeak:F5} m)");
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
            }
        }

        [UnityTest]
        public IEnumerator SlowLift_RaisesTheEdges_OnlyWithAVerticalResponse()
        {
            float previousCapture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            try
            {
                (LiquidSlosh responsive, ScriptedTankMotion responsiveMotion) =
                    CreateTank(new Vector3(-2f, 0f, 0f), SloshMath.WaterKinematicViscosity);
                (LiquidSlosh ideal, ScriptedTankMotion idealMotion) =
                    CreateTank(new Vector3(2f, 0f, 0f), SloshMath.WaterKinematicViscosity);
                responsive.VerticalResponse = 0.1f;
                ideal.VerticalResponse = 0f;

                // 10 cm up and down at 0.5 Hz: peak a = AΩ² ≈ 1 m/s², far below the m = 2 mode (7.8 rad/s), so the
                // mode follows quasi-statically: β ≈ c·(½ per axis)·ℓ·a/g ≈ 0.1 · 0.5 · 0.5 m · 0.1 ≈ 2.5 mm.
                foreach (ScriptedTankMotion motion in new[] { responsiveMotion, idealMotion })
                {
                    motion.Mode = ScriptedTankMotion.MotionMode.Sine;
                    motion.Amplitude = new Vector3(0f, 0.1f, 0f);
                    motion.Frequency = new Vector3(0f, 0.5f, 0f);
                    motion.Play();
                }

                float responsivePeak = 0f;
                float idealPeak = 0f;
                for (int frame = 0; frame < 60 * 4; frame++)
                {
                    yield return null;
                    responsivePeak = Mathf.Max(responsivePeak, Mathf.Abs(responsive.EvenModeAmplitudes.x));
                    idealPeak = Mathf.Max(idealPeak, Mathf.Abs(ideal.EvenModeAmplitudes.x));
                    Assert.AreEqual(0f, responsive.LiftGap, "a 0.1 g motion must not lift the liquid off");
                }

                Assert.That(responsivePeak, Is.GreaterThan(0.0015f), $"edges did not follow the lift ({responsivePeak:F5} m)");
                Assert.That(idealPeak, Is.LessThan(0.0002f), $"ideal fluid reacted directly ({idealPeak:F5} m)");
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
            }
        }

        [UnityTest]
        public IEnumerator PullingDownFasterThanGravity_LiftsTheLiquidOff_KeepsItsVolume_AndSplashesOnLanding()
        {
            float previousCapture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            try
            {
                (LiquidSlosh slosh, ScriptedTankMotion motion) =
                    CreateTank(Vector3.zero, SloshMath.WaterKinematicViscosity);
                motion.enabled = false;
                float landingSpeed = 0f;
                slosh.Landed += (liquid, speed) => landingSpeed = speed;
                for (int frame = 0; frame < 5; frame++)
                {
                    yield return null;
                }

                float restSurface = slosh.SurfacePoint.y;
                Assert.AreEqual(0f, slosh.LiftGap);

                // Pull the tank down at 2g for 0.1 s (six frames), then hold it still: the liquid floats up at +g
                // relative to the tank, and lands when the tank stops.
                float maxGap = 0f;
                for (int frame = 1; frame <= 6; frame++)
                {
                    float t = frame / 60f;
                    slosh.transform.position = new Vector3(0f, -SloshMath.Gravity * t * t, 0f);
                    yield return null;
                    maxGap = Mathf.Max(maxGap, slosh.LiftGap);
                    if (slosh.LiftGap > 0f)
                    {
                        double placed = slosh.PlacedLiquidVolume();
                        Assert.AreEqual(slosh.LiquidVolume, placed, 1e-6 * slosh.LiquidVolume, "floating changed the volume");
                        // Upright box: constant cross-section, so the whole layer moves up by exactly the gap.
                        float rise = slosh.SurfacePoint.y - slosh.transform.position.y - restSurface;
                        Assert.AreEqual(slosh.LiftGap, rise, 1e-4f, "the surface must rise with the floating liquid");
                    }
                }

                Assert.That(maxGap, Is.GreaterThan(0.01f), $"liquid did not lift off ({maxGap:F4} m)");

                float lowestCentreMode = 0f;
                for (int frame = 0; frame < 60; frame++)
                {
                    yield return null;
                    lowestCentreMode = Mathf.Min(lowestCentreMode, slosh.EvenModeAmplitudes.x);
                }

                Assert.AreEqual(0f, slosh.LiftGap, "liquid never landed");
                Assert.That(landingSpeed, Is.GreaterThan(0.5f), "the Landed event did not report the impact");
                Assert.That(lowestCentreMode, Is.LessThan(-0.001f), $"landing made no splash ({lowestCentreMode:F5} m)");
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
            }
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
            Assert.AreEqual(SloshMath.RectangularFrequency(2f * half, slosh.FillDepth), slosh.NaturalFrequencyX, 1e-3f);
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
                Assert.AreEqual(volume, slosh.PlacedLiquidVolume(), 1e-6 * volume, $"volume not kept at {roll}°");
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
