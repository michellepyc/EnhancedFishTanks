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
    /// Builds tanks with spray in code and checks that a still tank throws nothing, a hard knock throws droplets that
    /// are all gone again once the water settles, honey hardly splashes at all, and droplets leave a tank only
    /// through its open faces.
    /// </summary>
    public class LiquidSplashTests
    {
        private readonly List<Object> _created = new List<Object>();
        private float _previousCapture;

        [SetUp]
        public void SetUp()
        {
            // A fixed 1/60 s clock: deterministic and immune to editor stalls.
            _previousCapture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureDeltaTime = _previousCapture;
            foreach (Object o in _created)
            {
                Object.Destroy(o);
            }

            _created.Clear();
        }

        [UnityTest]
        public IEnumerator StillTank_ThrowsNoSpray()
        {
            (_, LiquidSplash splash, _) = CreateTank(Vector3.zero, 1e-6f);
            for (int frame = 0; frame < 60; frame++)
            {
                yield return null;
                Assert.AreEqual(0, splash.DropletCount);
            }
        }

        [UnityTest]
        public IEnumerator HardKnock_ThrowsSpray_ThatIsGoneOnceTheWaterSettles()
        {
            (_, LiquidSplash splash, ScriptedTankMotion motion) = CreateTank(Vector3.zero, 1e-6f);
            yield return null;
            Knock(motion);

            int peak = 0;
            for (int frame = 0; frame < 120; frame++)
            {
                yield return null;
                peak = Mathf.Max(peak, splash.DropletCount);
            }

            Assert.That(peak, Is.GreaterThan(5), "a hard knock should throw spray");

            // Droplets live at most 2 s and the slosh dies down: after 6 s more there are none left in the air.
            for (int frame = 0; frame < 360; frame++)
            {
                yield return null;
            }

            Assert.AreEqual(0, splash.DropletCount, "droplets left over long after the splash");
        }

        [UnityTest]
        public IEnumerator Honey_HardlySplashes()
        {
            (_, LiquidSplash water, ScriptedTankMotion waterMotion) = CreateTank(new Vector3(-2f, 0f, 0f), 1e-6f);
            (_, LiquidSplash honey, ScriptedTankMotion honeyMotion) = CreateTank(new Vector3(2f, 0f, 0f), 2e-3f);
            yield return null;
            Knock(waterMotion);
            Knock(honeyMotion);

            int waterPeak = 0;
            int honeyPeak = 0;
            for (int frame = 0; frame < 120; frame++)
            {
                yield return null;
                waterPeak = Mathf.Max(waterPeak, water.DropletCount);
                honeyPeak = Mathf.Max(honeyPeak, honey.DropletCount);
            }

            Assert.That(waterPeak, Is.GreaterThan(5));
            Assert.That(honeyPeak, Is.LessThan(0.2f * waterPeak), $"honey {honeyPeak} vs water {waterPeak}");
        }

        [UnityTest]
        public IEnumerator ClosedTank_KeepsEverySprayDropletInside_AndAnOpenTopLetsSomeOut()
        {
            (LiquidSlosh closed, LiquidSplash closedSplash, ScriptedTankMotion closedMotion) =
                CreateTank(new Vector3(-2f, 0f, 0f), 1e-6f, BoxFaces.None);
            (LiquidSlosh open, LiquidSplash openSplash, ScriptedTankMotion openMotion) =
                CreateTank(new Vector3(2f, 0f, 0f), 1e-6f);
            yield return null;
            Knock(closedMotion);
            Knock(openMotion);

            ParticleSystem closedSystem = closedSplash.GetComponent<ParticleSystem>();
            ParticleSystem openSystem = openSplash.GetComponent<ParticleSystem>();
            var particles = new ParticleSystem.Particle[1024];
            int closedPeak = 0;
            int escaped = 0;
            Vector3 checkedPose = closed.transform.position;
            for (int frame = 0; frame < 120; frame++)
            {
                yield return null;
                closedPeak = Mathf.Max(closedPeak, closedSplash.DropletCount);
                // A test resumes after the next frame's Update: the tank has already moved on, but the droplets are
                // still where the spray last checked them, against the pose the tank had at the previous resume.
                Bounds closedBox = new Bounds(checkedPose, closed.GetComponent<BoxTankVolume>().InnerSize);
                checkedPose = closed.transform.position;
                closedBox.Expand(0.01f);
                int count = closedSystem.GetParticles(particles);
                for (int i = 0; i < count; i++)
                {
                    if (particles[i].remainingLifetime > 0f)
                    {
                        Assert.IsTrue(closedBox.Contains(particles[i].position),
                            $"a droplet went through the closed tank's glass at {particles[i].position}");
                    }
                }

                float top = open.transform.position.y + 0.5f * open.GetComponent<BoxTankVolume>().InnerSize.y;
                count = openSystem.GetParticles(particles);
                for (int i = 0; i < count; i++)
                {
                    if (particles[i].position.y > top)
                    {
                        escaped++;
                    }
                }
            }

            Assert.That(closedPeak, Is.GreaterThan(5), "the closed tank should still splash inside");
            Assert.That(escaped, Is.GreaterThan(0), "spray should fly out of an open top");
        }

        /// <summary>A sharp 30 cm sideways shove and back in a third of a second.</summary>
        private static void Knock(ScriptedTankMotion motion)
        {
            motion.Mode = ScriptedTankMotion.MotionMode.Impulse;
            motion.ImpulseDisplacement = new Vector3(0.3f, 0f, 0f);
            motion.ImpulseDuration = 0.3f;
            motion.Play();
        }

        private (LiquidSlosh, LiquidSplash, ScriptedTankMotion) CreateTank(Vector3 position, float viscosity,
            BoxFaces openFaces = BoxFaces.Top)
        {
            LiquidPreset preset = ScriptableObject.CreateInstance<LiquidPreset>();
            _created.Add(preset);
            SetPrivate(preset, "_kinematicViscosity", viscosity);

            // Built inactive so every reference is in place before Awake runs.
            var tank = new GameObject("SplashTank");
            tank.SetActive(false);
            tank.transform.position = position;
            _created.Add(tank);
            var motion = tank.AddComponent<ScriptedTankMotion>();
            tank.AddComponent<BoxTankVolume>().OpenFaces = openFaces;
            var slosh = tank.AddComponent<LiquidSlosh>();
            slosh.FillLevel01 = 0.8f;
            slosh.Preset = preset;

            var child = new GameObject("Splash");
            child.transform.SetParent(tank.transform, false);
            child.AddComponent<ParticleSystem>();
            var splash = child.AddComponent<LiquidSplash>();

            tank.SetActive(true);
            motion.Stop(returnToBasePose: false);
            return (slosh, splash, motion);
        }

        private static void SetPrivate(Object target, string field, object value)
        {
            // Preset values are Inspector-only fields; tests assign them the way the Inspector would.
            System.Reflection.FieldInfo info = target.GetType().GetField(field,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.IsNotNull(info, $"field {field} not found");
            info.SetValue(target, value);
        }
    }
}
