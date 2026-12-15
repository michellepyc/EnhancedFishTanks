using System.Collections;
using EnhancedFishtanks.Liquid;
using EnhancedFishtanks.Tank;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Builds minimal tanks in code (no prefab or scene dependency) and checks that the liquid renderer instances
    /// its materials per tank and pushes a valid container and surface every frame.
    /// </summary>
    public class LiquidRendererTests
    {
        private static readonly int SurfacePointId = Shader.PropertyToID("_SurfacePoint");
        private static readonly int SurfaceNormalId = Shader.PropertyToID("_SurfaceNormal");
        private static readonly int BoxHalfExtentsId = Shader.PropertyToID("_BoxHalfExtents");
        private static readonly int RippleId = Shader.PropertyToID("_Ripple");
        private static readonly int FoamParamsId = Shader.PropertyToID("_FoamParams");

        private readonly System.Collections.Generic.List<Object> _created = new System.Collections.Generic.List<Object>();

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
        public IEnumerator PushesLevelSurfaceAtFillHeight_AndContainerSize()
        {
            LiquidRenderer renderer = CreateTank(new Vector3(0f, 1f, 0f), Quaternion.identity, 0.8f);
            yield return null;
            yield return null;

            Material body = renderer.BodyMaterial;
            Vector4 half = body.GetVector(BoxHalfExtentsId);
            Assert.AreEqual(1f, half.w, "values not marked as set");
            Assert.AreEqual(0.5f, half.x, 1e-5f);
            Assert.AreEqual(0.3f, half.y, 1e-5f);
            Assert.AreEqual(0.25f, half.z, 1e-5f);

            // Centre at y = 1, inner height 0.6, 80 % full: 1 − 0.3 + 0.8 · 0.6 = 1.18.
            Assert.AreEqual(1.18f, body.GetVector(SurfacePointId).y, 1e-4f);
            Assert.AreEqual(1f, body.GetVector(SurfaceNormalId).y, 1e-5f);
            Assert.AreEqual(body.GetVector(SurfacePointId), renderer.SurfaceMaterial.GetVector(SurfacePointId));
        }

        [UnityTest]
        public IEnumerator RotatedTank_KeepsSurfaceWorldLevel()
        {
            LiquidRenderer renderer = CreateTank(Vector3.zero, Quaternion.Euler(0f, 0f, 30f), 0.5f);
            yield return null;
            yield return null;

            Vector4 normal = renderer.BodyMaterial.GetVector(SurfaceNormalId);
            Assert.AreEqual(0f, normal.x, 1e-5f);
            Assert.AreEqual(1f, normal.y, 1e-5f);
            // 50 % of a box is exact at any tilt by symmetry: the surface passes through the centre.
            Assert.AreEqual(0f, renderer.BodyMaterial.GetVector(SurfacePointId).y, 1e-4f);
        }

        [UnityTest]
        public IEnumerator EachTankGetsItsOwnMaterialInstances()
        {
            Material sharedBody = new Material(Shader.Find("EnhancedFishtanks/LiquidBody"));
            Material sharedSurface = new Material(Shader.Find("EnhancedFishtanks/LiquidSurface"));
            _created.Add(sharedBody);
            _created.Add(sharedSurface);

            LiquidRenderer a = CreateTank(new Vector3(-2f, 0f, 0f), Quaternion.identity, 0.3f, sharedSurface, sharedBody);
            LiquidRenderer b = CreateTank(new Vector3(2f, 0f, 0f), Quaternion.identity, 0.9f, sharedSurface, sharedBody);
            yield return null;
            yield return null;

            Assert.AreNotSame(sharedBody, a.BodyMaterial);
            Assert.AreNotSame(a.BodyMaterial, b.BodyMaterial);
            Assert.AreNotSame(a.SurfaceMaterial, b.SurfaceMaterial);
            // Different fill levels must stay different: no shared state between tanks.
            Assert.AreNotEqual(a.BodyMaterial.GetVector(SurfacePointId).y, b.BodyMaterial.GetVector(SurfacePointId).y);
            Assert.AreEqual(0f, sharedBody.GetVector(BoxHalfExtentsId).w, "the shared material was written to");
        }

        [UnityTest]
        public IEnumerator PresetLookIsCopiedIntoTheInstances()
        {
            var preset = ScriptableObject.CreateInstance<LiquidPreset>();
            _created.Add(preset);
            SetPrivate(preset, "_waterColor", new Color(0.9f, 0.5f, 0.1f, 0.9f));
            SetPrivate(preset, "_absorption", 7f);
            SetPrivate(preset, "_absorptionPerChannel", new Vector3(0.45f, 1f, 1.6f));
            SetPrivate(preset, "_thicknessDarkening", 0.8f);

            LiquidRenderer renderer = CreateTank(Vector3.zero, Quaternion.identity, 0.5f, preset: preset);
            yield return null;

            // Materials round-trip colours through their own storage, so compare per channel with a tolerance.
            Color water = renderer.BodyMaterial.GetColor("_WaterColor");
            Assert.AreEqual(0.9f, water.r, 1e-3f);
            Assert.AreEqual(0.5f, water.g, 1e-3f);
            Assert.AreEqual(0.1f, water.b, 1e-3f);
            Assert.AreEqual(0.9f, water.a, 1e-3f);
            Assert.AreEqual(7f, renderer.SurfaceMaterial.GetFloat("_Absorption"));
            Assert.AreEqual(new Vector4(0.45f, 1f, 1.6f, 0.8f), renderer.BodyMaterial.GetVector("_AbsorptionTint"));
            Assert.AreEqual(new Vector4(0.45f, 1f, 1.6f, 0.8f), renderer.SurfaceMaterial.GetVector("_AbsorptionTint"));
            Assert.AreEqual(7f, renderer.BodyMaterial.GetFloat("_Absorption"));
        }

        [UnityTest]
        public IEnumerator Ripples_IdleAtRest_GrowWithShaking_AndViscositySmoothsThem()
        {
            float previousCapture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            try
            {
                LiquidPreset honey = ScriptableObject.CreateInstance<LiquidPreset>();
                _created.Add(honey);
                SetPrivate(honey, "_kinematicViscosity", 2e-3f);

                LiquidRenderer water = CreateTank(new Vector3(-2f, 0f, 0f), Quaternion.identity, 0.8f);
                LiquidRenderer viscous = CreateTank(new Vector3(2f, 0f, 0f), Quaternion.identity, 0.8f, preset: honey);
                for (int frame = 0; frame < 5; frame++)
                {
                    yield return null;
                }

                // At rest: the idle shimmer, 10 % of full strength (a·k = 0.004 for the longest ripple).
                Vector4 rest = water.BodyMaterial.GetVector(RippleId);
                float longest = LiquidEffectsMath.RippleWavenumber(0);
                Assert.AreEqual(LiquidEffectsMath.IdleRippleLevel * LiquidEffectsMath.RippleSteepness, rest.x * longest, 2e-4f);
                Assert.AreEqual(rest, water.SurfaceMaterial.GetVector(RippleId));

                foreach (LiquidRenderer renderer in new[] { water, viscous })
                {
                    var motion = renderer.transform.parent.gameObject.AddComponent<ScriptedTankMotion>();
                    motion.Mode = ScriptedTankMotion.MotionMode.Noise;
                    motion.Amplitude = new Vector3(0.2f, 0.05f, 0.2f);
                    motion.Frequency = new Vector3(2f, 2f, 2f);
                    motion.Play();
                }

                for (int frame = 0; frame < 60; frame++)
                {
                    yield return null;
                }

                Vector4 shaken = water.BodyMaterial.GetVector(RippleId);
                Vector4 shakenHoney = viscous.BodyMaterial.GetVector(RippleId);
                Assert.That(shaken.x, Is.GreaterThan(3f * rest.x), "ripples did not grow with shaking");
                Assert.That(shakenHoney.z, Is.LessThan(0.15f * shaken.z), "honey should smooth the short ripples");
                Assert.That(shaken.w, Is.GreaterThan(rest.w), "the ripple clock did not advance");
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
            }
        }

        [UnityTest]
        public IEnumerator Foam_SettlesAtRestFoam_RisesWithShaking_AndBurstsOnLanding()
        {
            float previousCapture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            try
            {
                LiquidPreset soda = ScriptableObject.CreateInstance<LiquidPreset>();
                _created.Add(soda);
                SetPrivate(soda, "_restFoam", 0.4f);
                SetPrivate(soda, "_foamLifetime", 0.5f);
                SetPrivate(soda, "_foamHeadThickness", 0.01f);

                LiquidRenderer renderer = CreateTank(Vector3.zero, Quaternion.identity, 0.8f, preset: soda);
                for (int frame = 0; frame < 60; frame++)
                {
                    yield return null;
                }

                // At rest the foam settles on the preset's resting foam, and the uniform carries it.
                Vector4 rest = renderer.BodyMaterial.GetVector(FoamParamsId);
                Assert.AreEqual(0.4f, renderer.FoamAmount, 0.01f);
                Assert.AreEqual(renderer.FoamAmount, rest.x, 1e-6f);
                Assert.AreEqual(LiquidEffectsMath.FoamBandWidth(rest.x, 0.25f), rest.y, 1e-6f);
                Assert.AreEqual(LiquidEffectsMath.MeniscusWidth + 0.01f * rest.x, rest.z, 1e-6f);
                Assert.AreEqual(rest, renderer.SurfaceMaterial.GetVector(FoamParamsId));

                // Pull the tank down at 2g for 0.1 s, then stop: the liquid lifts off, lands and splashes foam.
                Transform tank = renderer.transform.parent;
                float peak = 0f;
                for (int frame = 1; frame <= 6; frame++)
                {
                    float t = frame / 60f;
                    tank.position = new Vector3(0f, -SloshMath.Gravity * t * t, 0f);
                    yield return null;
                }

                for (int frame = 0; frame < 20; frame++)
                {
                    yield return null;
                    peak = Mathf.Max(peak, renderer.FoamAmount);
                }

                Assert.That(peak, Is.GreaterThan(0.7f), $"no foam burst on landing (peak {peak:F2})");

                // And it dies back down to the resting foam over the lifetime.
                for (int frame = 0; frame < 180; frame++)
                {
                    yield return null;
                }

                Assert.AreEqual(0.4f, renderer.FoamAmount, 0.03f);
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
            }
        }

        [UnityTest]
        public IEnumerator Glass_GetsItsOwnInstance_WithTheLiquidLineAndVeil()
        {
            LiquidPreset cola = ScriptableObject.CreateInstance<LiquidPreset>();
            _created.Add(cola);
            SetPrivate(cola, "_absorption", 90f);
            Material sharedGlass = new Material(Shader.Find("EnhancedFishtanks/Glass"));
            _created.Add(sharedGlass);

            LiquidRenderer water = CreateTank(new Vector3(-2f, 0f, 0f), Quaternion.identity, 0.8f, glass: sharedGlass);
            LiquidRenderer dark = CreateTank(new Vector3(2f, 0f, 0f), Quaternion.identity, 0.8f, preset: cola, glass: sharedGlass);
            yield return null;
            yield return null;

            Material waterGlass = water.transform.parent.Find("Glass").GetComponent<MeshRenderer>().sharedMaterial;
            Material darkGlass = dark.transform.parent.Find("Glass").GetComponent<MeshRenderer>().sharedMaterial;
            Assert.AreNotSame(sharedGlass, waterGlass, "the glass must get its own instance");
            Assert.AreNotSame(waterGlass, darkGlass);
            Assert.AreEqual(0f, sharedGlass.GetVector("_ContainerCentre").w, "the shared glass material was written to");

            Vector4 waterVeil = waterGlass.GetVector("_LiquidVeil");
            Vector4 darkVeil = darkGlass.GetVector("_LiquidVeil");
            Assert.AreEqual(1f, waterGlass.GetVector("_ContainerCentre").w);
            // 80 % of the default 0.6 m tank centred at y = 0: the liquid line is at 0.18 m.
            Assert.AreEqual(0.18f, waterVeil.x, 1e-3f);
            // Veil = the liquid's opacity across the mean width (0.5 + 0.25 m): shader defaults σ = 1.5, opacity 0.92.
            Assert.AreEqual((1f - Mathf.Exp(-1.5f * 0.75f)) * 0.92f, waterVeil.y, 1e-3f);
            // Fully absorbing: the veil reaches the liquid's maximum opacity (the preset default 0.95).
            Assert.That(darkVeil.y, Is.GreaterThanOrEqualTo(0.94f), "a dark liquid should hide the glass behind it");
            Assert.That(darkVeil.y, Is.GreaterThan(waterVeil.y));
        }

        [UnityTest]
        public IEnumerator Overrides_GiveOneContainerItsOwnColourAndViscosity_AndLeaveThePresetAlone()
        {
            var preset = ScriptableObject.CreateInstance<LiquidPreset>();
            _created.Add(preset);
            SetPrivate(preset, "_waterColor", new Color(0.9f, 0.1f, 0.1f, 0.9f));
            LiquidRenderer plain = CreateTank(new Vector3(-2f, 0f, 0f), Quaternion.identity, 0.5f, preset: preset);
            LiquidRenderer tinted = CreateTank(new Vector3(2f, 0f, 0f), Quaternion.identity, 0.5f, preset: preset);
            var slosh = tinted.GetComponentInParent<LiquidSlosh>();
            var overrides = slosh.gameObject.AddComponent<LiquidOverrides>();
            overrides.WaterColor = new Color(0.1f, 0.8f, 0.2f, 0.7f);
            overrides.KinematicViscosity = 2e-3f;
            yield return null;
            yield return null;

            AssertColor(new Color(0.1f, 0.8f, 0.2f, 0.7f), tinted.BodyMaterial.GetColor("_WaterColor"));
            Assert.AreEqual(2e-3f, slosh.KinematicViscosity, 1e-9f);
            // The other container and the shared asset keep the preset's values.
            AssertColor(new Color(0.9f, 0.1f, 0.1f, 0.9f), plain.BodyMaterial.GetColor("_WaterColor"));
            AssertColor(new Color(0.9f, 0.1f, 0.1f, 0.9f), preset.WaterColor);
            Assert.AreEqual(SloshMath.WaterKinematicViscosity, preset.KinematicViscosity, 1e-12f);
        }

        [UnityTest]
        public IEnumerator Overrides_ChangedWhilePlaying_ReachTheMaterial_AndDisablingRestoresThePreset()
        {
            var preset = ScriptableObject.CreateInstance<LiquidPreset>();
            _created.Add(preset);
            SetPrivate(preset, "_waterColor", new Color(0.9f, 0.1f, 0.1f, 0.9f));
            LiquidRenderer renderer = CreateTank(Vector3.zero, Quaternion.identity, 0.5f, preset: preset);
            var slosh = renderer.GetComponentInParent<LiquidSlosh>();
            var overrides = slosh.gameObject.AddComponent<LiquidOverrides>();
            yield return null;

            overrides.WaterColor = new Color(0.2f, 0.3f, 0.9f, 0.6f);
            yield return null;
            AssertColor(new Color(0.2f, 0.3f, 0.9f, 0.6f), renderer.BodyMaterial.GetColor("_WaterColor"));

            overrides.enabled = false;
            Assert.AreSame(preset, slosh.Preset);
            yield return null;
            AssertColor(new Color(0.9f, 0.1f, 0.1f, 0.9f), renderer.BodyMaterial.GetColor("_WaterColor"));
        }

        private static void AssertColor(Color expected, Color actual)
        {
            // Materials round-trip colours through their own storage: compare per channel with a tolerance.
            Assert.AreEqual(expected.r, actual.r, 1e-3f, "r");
            Assert.AreEqual(expected.g, actual.g, 1e-3f, "g");
            Assert.AreEqual(expected.b, actual.b, 1e-3f, "b");
            Assert.AreEqual(expected.a, actual.a, 1e-3f, "a");
        }

        private LiquidRenderer CreateTank(Vector3 position, Quaternion rotation, float fill,
            Material surfaceMaterial = null, Material bodyMaterial = null, LiquidPreset preset = null,
            Material glass = null)
        {
            // Built inactive so every reference is in place before Awake runs.
            var tank = new GameObject("TestTank");
            tank.SetActive(false);
            tank.transform.SetPositionAndRotation(position, rotation);
            _created.Add(tank);
            tank.AddComponent<BoxTankVolume>();
            var slosh = tank.AddComponent<LiquidSlosh>();
            slosh.FillLevel01 = fill;
            slosh.Preset = preset;

            var liquid = new GameObject("Liquid");
            liquid.transform.SetParent(tank.transform, false);
            MeshRenderer surface = CreateRenderer(liquid.transform, "LiquidSurface",
                surfaceMaterial, "EnhancedFishtanks/LiquidSurface");
            MeshRenderer body = CreateRenderer(liquid.transform, "LiquidBody", bodyMaterial, "EnhancedFishtanks/LiquidBody");

            var renderer = liquid.AddComponent<LiquidRenderer>();
            SetPrivate(renderer, "_surfaceRenderer", surface);
            SetPrivate(renderer, "_bodyRenderer", body);
            if (glass != null)
            {
                var glassObject = new GameObject("Glass");
                glassObject.transform.SetParent(tank.transform, false);
                glassObject.AddComponent<MeshFilter>();
                var glassRenderer = glassObject.AddComponent<MeshRenderer>();
                glassRenderer.sharedMaterial = glass;
                SetPrivate(renderer, "_glassRenderer", glassRenderer);
            }

            tank.SetActive(true);
            return renderer;
        }

        private MeshRenderer CreateRenderer(Transform parent, string name, Material material, string shaderName)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>();
            var meshRenderer = go.AddComponent<MeshRenderer>();
            if (material == null)
            {
                material = new Material(Shader.Find(shaderName));
                _created.Add(material);
            }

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
