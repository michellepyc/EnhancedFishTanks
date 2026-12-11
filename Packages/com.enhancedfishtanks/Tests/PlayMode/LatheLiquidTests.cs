using System.Collections;
using System.Collections.Generic;
using EnhancedFishtanks.Containers;
using EnhancedFishtanks.Liquid;
using EnhancedFishtanks.Tank;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Builds lathed containers (a cup) in code and checks the liquid end to end: slosh responds with the cylinder
    /// modes, stays finite and inside the cup under hard shaking, and the renderer sends the lathe shape to the
    /// shaders.
    /// </summary>
    public class LatheLiquidTests
    {
        private const float CupRadius = 0.04f;
        private const float BottleHeight = 0.25f;
        private const float CupHeight = 0.10f;

        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
            {
                Object.Destroy(o);
            }

            _created.Clear();
            Time.captureDeltaTime = 0f;
        }

        [UnityTest]
        public IEnumerator Cup_SloshesAtCylinderFrequency_AndRespondsToAJerk()
        {
            (LiquidSlosh slosh, ScriptedTankMotion motion) = CreateCup(Vector3.zero, 0.7f);
            yield return null;

            motion.ImpulseDisplacement = new Vector3(0.02f, 0f, 0f);
            motion.ImpulseDuration = 0.2f;
            motion.Play();
            float peak = 0f;
            float start = Time.time;
            while (Time.time - start < 0.6f)
            {
                yield return null;
                peak = Mathf.Max(peak, Mathf.Abs(SloshProbe.SlopeX(slosh)));
            }

            Assert.That(peak, Is.GreaterThan(0.05f), "the cup's surface did not tilt");

            // Then it swings freely at ω² = g·k·tanh(kh), k = 1.8412/R, h = 70 % of 10 cm (light damping shifts it
            // by well under 1 %).
            var measured = new float[1];
            yield return SloshProbe.MeasureFrequency(slosh, 1.5f, measured);
            Assert.AreEqual(CylinderModes.FirstModeFrequency(CupRadius, 0.07f), measured[0],
                0.02f * measured[0]);
        }

        [UnityTest]
        public IEnumerator Cup_HardShaking_StaysFiniteAndInside()
        {
            (LiquidSlosh slosh, ScriptedTankMotion motion) = CreateCup(Vector3.zero, 0.7f);
            motion.Mode = ScriptedTankMotion.MotionMode.Noise;
            motion.Amplitude = new Vector3(0.05f, 0.03f, 0.05f);
            motion.Frequency = new Vector3(5f, 4f, 6f);
            motion.Play();

            float start = Time.time;
            while (Time.time - start < 5f)
            {
                yield return null;
                Assert.IsTrue(MotionMath.IsFinite(slosh.SurfaceNormal) && MotionMath.IsFinite(slosh.ModeAmplitudesX) &&
                              MotionMath.IsFinite(slosh.ModeAmplitudesZ), "NaN surface");
                // 70 % of 10 cm: 3 cm to the rim.
                Assert.That(SloshProbe.PeakRise(slosh), Is.LessThanOrEqualTo(0.03f + 1e-5f));
                Assert.That(Vector3.Angle(Vector3.up, slosh.SurfaceNormal), Is.LessThan(20f));
            }
        }

        [UnityTest]
        public IEnumerator Renderer_SendsLatheShapeToShaders()
        {
            (LiquidSlosh slosh, _) = CreateCup(new Vector3(0f, 1f, 0f), 0.5f);
            var liquid = new GameObject("Liquid");
            liquid.transform.SetParent(slosh.transform, false);
            MeshRenderer surface = CreateRenderer(liquid.transform, "EnhancedFishtanks/LiquidSurface");
            MeshRenderer body = CreateRenderer(liquid.transform, "EnhancedFishtanks/LiquidBody");
            liquid.SetActive(false);
            var renderer = liquid.AddComponent<LiquidRenderer>();
            SetPrivate(renderer, "_surfaceRenderer", surface);
            SetPrivate(renderer, "_bodyRenderer", body);
            liquid.SetActive(true);
            yield return null;
            yield return null;

            Material material = renderer.BodyMaterial;
            Assert.AreEqual(1f, material.GetFloat("_ContainerType"));
            Assert.AreEqual(CupHeight, material.GetFloat("_LatheHeight"), 1e-5f);
            Assert.AreEqual(CupRadius, material.GetVector("_LatheProfile2").z, 1e-5f);
            Vector4 bounds = material.GetVector("_BoxHalfExtents");
            Assert.AreEqual(CupRadius, bounds.x, 1e-5f);
            Assert.AreEqual(0.5f * CupHeight, bounds.y, 1e-5f);
            Assert.AreEqual(1f, bounds.w);
            // Cup base at y = 1, half full: surface at 1.05.
            Assert.AreEqual(1.05f, material.GetVector("_SurfacePoint").y, 1e-4f);
        }

        [UnityTest]
        public IEnumerator BottleFilledIntoItsShoulder_SloshesWithTheNarrowerSurface()
        {
            // 80 % of 25 cm puts the surface in the shoulder (body radius 4 cm narrows towards the 1.2 cm neck).
            (LiquidSlosh slosh, ScriptedTankMotion motion) =
                CreateLathe(Vector3.zero, 0.8f, BottleRadii(), BottleHeight);
            yield return null;

            float surfaceRadius = slosh.SurfaceCentre.z;
            float depth = slosh.SurfacePoint.y - slosh.BottomPoint.y;
            Assert.That(surfaceRadius, Is.LessThan(0.03f).And.GreaterThan(0.012f), "surface not in the shoulder");
            // Upright: the surface frame is a circle of that radius centred on the axis.
            Assert.AreEqual(surfaceRadius, slosh.SurfaceFrame.z, 1e-5f);
            Assert.AreEqual(surfaceRadius, slosh.SurfaceFrame.w, 1e-5f);
            Assert.AreEqual(0f, slosh.SurfaceCentre.x, 1e-5f);

            // A small jerk, then the free swing: at the narrow surface's frequency, faster than the body's.
            motion.ImpulseDisplacement = new Vector3(0.005f, 0f, 0f);
            motion.ImpulseDuration = 0.1f;
            motion.Play();
            Time.captureDeltaTime = 1f / 240f;
            float jerkEnd = Time.time + 0.2f;
            while (Time.time < jerkEnd)
            {
                yield return null;
            }

            var measured = new float[1];
            yield return SloshProbe.MeasureFrequency(slosh, 1.5f, measured);
            Assert.AreEqual(CylinderModes.FirstModeFrequency(surfaceRadius, depth), measured[0], 0.02f * measured[0]);
            Assert.That(measured[0], Is.GreaterThan(CylinderModes.FirstModeFrequency(CupRadius, depth)),
                "should slosh faster than the body");
        }

        private (LiquidSlosh, ScriptedTankMotion) CreateCup(Vector3 position, float fill)
        {
            var radii = new float[LatheProfile.SampleCount];
            for (int i = 0; i < radii.Length; i++)
            {
                radii[i] = CupRadius;
            }

            return CreateLathe(position, fill, radii, CupHeight);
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

        private (LiquidSlosh, ScriptedTankMotion) CreateLathe(Vector3 position, float fill, float[] radii, float height)
        {
            var profile = ScriptableObject.CreateInstance<LatheProfile>();
            _created.Add(profile);
            profile.SetShape(radii, height, 0.003f);

            // Built inactive so the configuration is complete before Awake/OnEnable run.
            var cup = new GameObject("TestCup");
            cup.SetActive(false);
            cup.transform.position = position;
            _created.Add(cup);
            var motion = cup.AddComponent<ScriptedTankMotion>();
            motion.Mode = ScriptedTankMotion.MotionMode.Impulse;
            cup.AddComponent<TankMotionState>();
            cup.AddComponent<LatheTankVolume>().Profile = profile;
            var slosh = cup.AddComponent<LiquidSlosh>();
            slosh.FillLevel01 = fill;
            cup.SetActive(true);
            motion.Stop(returnToBasePose: false);
            return (slosh, motion);
        }

        private MeshRenderer CreateRenderer(Transform parent, string shaderName)
        {
            var go = new GameObject(shaderName);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>();
            var meshRenderer = go.AddComponent<MeshRenderer>();
            var material = new Material(Shader.Find(shaderName));
            _created.Add(material);
            meshRenderer.sharedMaterial = material;
            return meshRenderer;
        }

        private static void SetPrivate(Object target, string field, object value)
        {
            // The renderer's references are Inspector-only fields; tests assign them the way the Inspector would.
            System.Reflection.FieldInfo info = target.GetType().GetField(field,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.IsNotNull(info, $"field {field} not found");
            info.SetValue(target, value);
        }
    }
}
