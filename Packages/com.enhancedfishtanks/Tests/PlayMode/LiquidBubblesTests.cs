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
    /// Builds a tank with bubbles in code and checks that a fizzy liquid makes bubbles that stay inside the liquid,
    /// a still liquid at rest makes none, and bubbles rise fast in water but hang in honey.
    /// </summary>
    public class LiquidBubblesTests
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
        public IEnumerator Fizz_FillsTheLiquid_AndEveryBubbleStaysInsideBelowTheSurface()
        {
            (LiquidSlosh slosh, LiquidBubbles bubbles) = CreateTank(Vector3.zero, CreatePreset(60f, 1e-6f));
            var buffer = new ParticleSystem.Particle[1024];
            ParticleSystem system = bubbles.GetComponent<ParticleSystem>();
            var volume = slosh.GetComponent<BoxTankVolume>();

            for (int frame = 0; frame < 180; frame++)
            {
                yield return null;
                int count = system.GetParticles(buffer);
                for (int i = 0; i < count; i++)
                {
                    Vector3 world = bubbles.transform.TransformPoint(buffer[i].position);
                    float height = world.y - slosh.SurfacePoint.y - slosh.SurfaceHeightOffset(world);
                    // A bubble may have risen one frame's worth (0.25 m/s · 1/60 s) past the surface before it pops.
                    Assert.That(height, Is.LessThan(0.005f), $"bubble {height * 1000f:F1} mm above the surface");
                    Assert.That(volume.SignedDistanceToWall(world, out _), Is.GreaterThan(-0.001f), "bubble outside");
                }
            }

            // The fizz must build up a population (a live scene holds ~75 after 3 s; headless test runs fewer).
            Assert.That(bubbles.BubbleCount, Is.GreaterThan(15), "the fizz did not fill the liquid with bubbles");
        }

        [UnityTest]
        public IEnumerator Fizz_RisesInStreams_ClingsToTheGlass_AndPopsAtTheSurface()
        {
            (_, LiquidBubbles bubbles) = CreateTank(Vector3.zero, CreatePreset(60f, 1e-6f));
            int popped = 0;
            bubbles.BubblesPopped += (source, count) => popped += count;
            for (int frame = 0; frame < 120; frame++)
            {
                yield return null;
            }

            // Rising bubbles (not the clinging ones) stay in columns above the nucleation sites (wobble ≈ ±4 mm).
            ParticleSystem system = bubbles.GetComponent<ParticleSystem>();
            var buffer = new ParticleSystem.Particle[1024];
            int count = system.GetParticles(buffer);
            int rising = 0;
            int inColumns = 0;
            for (int i = 0; i < count; i++)
            {
                if (buffer[i].startLifetime > 13f)
                {
                    continue;
                }

                rising++;
                Vector3 world = bubbles.transform.TransformPoint(buffer[i].position);
                for (int site = 0; site < bubbles.SiteCount; site++)
                {
                    Vector3 offset = world - bubbles.SiteWorldPosition(site);
                    if (new Vector2(offset.x, offset.z).magnitude < 0.01f)
                    {
                        inColumns++;
                        break;
                    }
                }
            }

            Assert.That(rising, Is.GreaterThan(10));
            Assert.That(inColumns, Is.GreaterThanOrEqualTo(0.8f * rising), $"{inColumns} of {rising} bubbles in streams");
            Assert.AreEqual(12, bubbles.ClingingCount, "a fizzy liquid keeps its clinging bubbles");
            Assert.That(popped, Is.GreaterThan(0), "bubbles reaching the surface must be reported as popped");
        }

        [UnityTest]
        public IEnumerator StillWaterAtRest_MakesNoBubbles()
        {
            (_, LiquidBubbles bubbles) = CreateTank(Vector3.zero, CreatePreset(0f, 1e-6f));
            for (int frame = 0; frame < 120; frame++)
            {
                yield return null;
            }

            Assert.AreEqual(0, bubbles.BubbleCount);
        }

        [UnityTest]
        public IEnumerator BubblesRiseFastInWater_AndHangInHoney()
        {
            (_, LiquidBubbles water) = CreateTank(new Vector3(-2f, 0f, 0f), CreatePreset(60f, 1e-6f));
            (_, LiquidBubbles honey) = CreateTank(new Vector3(2f, 0f, 0f), CreatePreset(60f, 2e-3f));
            for (int frame = 0; frame < 60; frame++)
            {
                yield return null;
            }

            float waterRise = MeanUpwardSpeed(water);
            float honeyRise = MeanUpwardSpeed(honey);
            Assert.That(waterRise, Is.GreaterThan(0.2f), $"water bubbles too slow ({waterRise:F3} m/s)");
            Assert.That(honeyRise, Is.LessThan(0.002f), $"honey bubbles too fast ({honeyRise:F4} m/s)");
        }

        private static float MeanUpwardSpeed(LiquidBubbles bubbles)
        {
            ParticleSystem system = bubbles.GetComponent<ParticleSystem>();
            var buffer = new ParticleSystem.Particle[1024];
            int count = system.GetParticles(buffer);
            float sum = 0f;
            int rising = 0;
            for (int i = 0; i < count; i++)
            {
                // Bubbles clinging to the glass (marked by their long lifetime) do not rise; leave them out.
                if (buffer[i].startLifetime > 13f)
                {
                    continue;
                }

                sum += Vector3.Dot(bubbles.transform.TransformDirection(buffer[i].velocity), Vector3.up);
                rising++;
            }

            Assert.That(rising, Is.GreaterThan(5), "not enough rising bubbles to measure");
            return sum / rising;
        }

        private LiquidPreset CreatePreset(float fizzRate, float viscosity)
        {
            LiquidPreset preset = ScriptableObject.CreateInstance<LiquidPreset>();
            _created.Add(preset);
            SetPrivate(preset, "_fizzRate", fizzRate);
            SetPrivate(preset, "_kinematicViscosity", viscosity);
            return preset;
        }

        private (LiquidSlosh, LiquidBubbles) CreateTank(Vector3 position, LiquidPreset preset)
        {
            // Built inactive so every reference is in place before Awake runs.
            var tank = new GameObject("BubbleTank");
            tank.SetActive(false);
            tank.transform.position = position;
            _created.Add(tank);
            tank.AddComponent<BoxTankVolume>();
            var slosh = tank.AddComponent<LiquidSlosh>();
            slosh.FillLevel01 = 0.8f;
            slosh.Preset = preset;

            var child = new GameObject("Bubbles");
            child.transform.SetParent(tank.transform, false);
            child.AddComponent<ParticleSystem>();
            var bubbles = child.AddComponent<LiquidBubbles>();

            tank.SetActive(true);
            return (slosh, bubbles);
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
