using System.Collections;
using System.Collections.Generic;
using EnhancedFishtanks.Containers;
using EnhancedFishtanks.Input;
using EnhancedFishtanks.Liquid;
using EnhancedFishtanks.Tank;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Builds containers with openings in code and checks pouring: an upright cup keeps its liquid, a tilted cup
    /// drains down to its rim and no further, a tank with an open side empties, closed sides hold, an upturned bottle
    /// glugs out, a tank tipped towards two open faces pours through both, a bottle over a cup fills it through its
    /// mouth, a stream beside a cup or onto closed glass does not, and the stream is drawn only while pouring.
    /// </summary>
    public class LiquidPourTests
    {
        private const float CupRadius = 0.04f;
        private const float CupHeight = 0.1f;
        private const float BottleHeight = 0.25f;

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
        public IEnumerator UprightCup_KeepsItsLiquid()
        {
            (LiquidSlosh slosh, LiquidPour pour) = CreateLathe(Vector3.zero, 0.8f, CupRadii(), CupHeight);
            yield return null;
            // What it held before any pouring: what is left plus what has already gone.
            float start = slosh.LiquidVolume + pour.PouredVolume;
            for (int frame = 0; frame < 120; frame++)
            {
                yield return null;
                Assert.IsFalse(pour.IsPouring);
            }

            Assert.AreEqual(0f, pour.PouredVolume);
            Assert.AreEqual(start, slosh.LiquidVolume, 1e-9f);
        }

        [UnityTest]
        public IEnumerator TiltedCup_DrainsDownToItsRim_AndNoFurther()
        {
            (LiquidSlosh slosh, LiquidPour pour) = CreateLathe(Vector3.zero, 0.8f, CupRadii(), CupHeight);
            yield return null;
            // What it held before any pouring: what is left plus what has already gone.
            float start = slosh.LiquidVolume + pour.PouredVolume;

            // Tip it to 60° over a second, then hold it there while it pours.
            const float angle = 60f;
            float previous = start;
            int lastPouringFrame = -1;
            for (int frame = 0; frame < 420; frame++)
            {
                float tilt = Mathf.Min(frame / 60f, 1f) * angle;
                slosh.transform.rotation = Quaternion.Euler(0f, 0f, tilt);
                yield return null;
                Assert.That(slosh.LiquidVolume, Is.LessThanOrEqualTo(previous + 1e-9f), "pouring never adds liquid");
                previous = slosh.LiquidVolume;
                if (pour.IsPouring)
                {
                    lastPouringFrame = frame;
                }
            }

            Assert.That(lastPouringFrame, Is.LessThan(360), "pouring stops cleanly at the held film, not a trickle");

            // What a cup holds at 60°: everything below the lowest point of its rim.
            Vector3 upLocal = Quaternion.Inverse(Quaternion.Euler(0f, 0f, angle)) * Vector3.up;
            var mouth = ContainerOpening.Circle(new Vector3(0f, CupHeight, 0f), Vector3.up, Vector3.right, Vector3.forward,
                CupRadius);
            float rimLevel = Vector3.Dot(OpeningMath.LowestEdgePoint(mouth, upLocal), upLocal);
            float holds = (float)FillMath.LatheVolumeBelow(CupRadii(), CupHeight, upLocal, rimLevel);

            // Surface tension holds a film of OpeningMath.HeldFilm on the rim: up to that head over the tilted
            // surface's area stays (and a little more while the surface still sways).
            float surfaceArea = Mathf.PI * CupRadius * CupRadius / Mathf.Cos(angle * Mathf.Deg2Rad);
            Assert.That(pour.PouredVolume, Is.GreaterThan(0.1f * start), "a cup tipped to 60° must pour");
            Assert.That(slosh.LiquidVolume, Is.LessThanOrEqualTo(holds + 1.2f * OpeningMath.HeldFilm * surfaceArea),
                "kept more than fits below the rim");
            Assert.That(slosh.LiquidVolume, Is.GreaterThan(0.85f * holds), "poured out more than spills over the rim");
            Assert.AreEqual(start - slosh.LiquidVolume, pour.PouredVolume, 1e-3f * start, "volume bookkeeping");
        }

        [UnityTest]
        public IEnumerator TankWithAnOpenSide_Empties()
        {
            (LiquidSlosh slosh, LiquidPour pour) = CreateBox(Vector3.zero, 0.5f, BoxFaces.Top | BoxFaces.PositiveX);
            yield return null;
            // What it held before any pouring: what is left plus what has already gone.
            float start = slosh.LiquidVolume + pour.PouredVolume;
            for (int frame = 0; frame < 600; frame++)
            {
                yield return null;
            }

            // Over the bottom edge dh/dt = −C·h^1.5, h = (1/√h₀ + C t/2)^-2 with C = 0.62·⅔·√(2g)·w/A ≈ 1.83 /√m:
            // from 30 cm, about 8 mm (2.8 %) is left after 10 s.
            Assert.That(slosh.LiquidVolume, Is.LessThan(0.04f * start), "an open side lets almost all of it out");
            Assert.AreEqual(start - slosh.LiquidVolume, pour.PouredVolume, 1e-3f * start);
        }

        [UnityTest]
        public IEnumerator ClosedSides_DoNotLeak_WhenTilted()
        {
            // Tilted 20° about X, the fill stays below the rim: the closed sides hold it all.
            (LiquidSlosh slosh, LiquidPour pour) = CreateBox(Vector3.zero, 0.4f, BoxFaces.Top);
            for (int frame = 0; frame < 240; frame++)
            {
                slosh.transform.rotation = Quaternion.Euler(Mathf.Min(frame / 60f, 1f) * 20f, 0f, 0f);
                yield return null;
            }

            Assert.AreEqual(0f, pour.PouredVolume);
        }

        [UnityTest]
        public IEnumerator BottleTurnedOver_GlugsOutThroughItsNeck()
        {
            (LiquidSlosh bottle, LiquidPour pour) = CreateLathe(Vector3.zero, 0.6f, BottleRadii(), BottleHeight);
            bottle.transform.rotation = Quaternion.Euler(0f, 0f, 140f);
            yield return null;
            float start = bottle.LiquidVolume + pour.PouredVolume;
            for (int frame = 0; frame < 360; frame++)
            {
                yield return null;
            }

            // The neck is under the surface: an orifice, halved for the air bubbling back in, yet most of it is out.
            Assert.That(pour.PouredVolume, Is.GreaterThan(0.3f * start), "an upturned bottle must pour");
            Assert.AreEqual(start - bottle.LiquidVolume, pour.PouredVolume, 1e-3f * start, "volume bookkeeping");
        }

        [UnityTest]
        public IEnumerator BottleOverACup_FillsItThroughItsMouth()
        {
            // A 0.5 L cup, 10 % full: room for what the bottle pours in two seconds.
            (LiquidSlosh cup, LiquidPour cupPour) = CreateLathe(Vector3.zero, 0.1f, CupRadii(), CupHeight);
            AddPickProxy(cup.gameObject, new Vector3(2f * CupRadius, CupHeight, 2f * CupRadius), 0.5f * CupHeight);

            // The neck 7 cm above the cup's mouth and 2 cm off its axis, tipped 120°: the stream falls into the cup.
            Quaternion tipped = Quaternion.Euler(0f, 0f, 120f);
            Vector3 neck = new Vector3(0.02f, CupHeight + 0.07f, 0f);
            (LiquidSlosh bottle, LiquidPour pour) = CreateLathe(neck - tipped * new Vector3(0f, BottleHeight, 0f), 0.65f,
                BottleRadii(), BottleHeight);
            bottle.transform.rotation = tipped;
            // Before the first frame: the bottle pours from it on.
            float cupStart = cup.LiquidVolume;
            yield return null;

            for (int frame = 0; frame < 120; frame++)
            {
                yield return null;
            }

            Assert.That(pour.PouredVolume, Is.GreaterThan(0f), "the bottle must pour");
            Assert.That(pour.DeliveredVolume, Is.GreaterThan(0.9f * pour.PouredVolume),
                "a stream falling into an open cup must go in, not count as hitting its glass");
            Assert.AreEqual(0f, cupPour.PouredVolume, "the cup had room and did not run over");
            Assert.AreEqual(pour.DeliveredVolume, cup.LiquidVolume - cupStart, 1e-3f * pour.PouredVolume,
                "the cup gains what it receives");
        }

        [UnityTest]
        public IEnumerator StreamBesideACup_OrOntoClosedGlass_DoesNotFillIt()
        {
            // A cup 30 cm to the side of the first stream, and a closed tank (top at y = 0.3) under the second.
            (LiquidSlosh aside, _) = CreateLathe(new Vector3(0.3f, 0f, 0f), 0.3f, CupRadii(), CupHeight);
            AddPickProxy(aside.gameObject, new Vector3(2f * CupRadius, CupHeight, 2f * CupRadius), 0.5f * CupHeight);
            (LiquidSlosh closed, _) = CreateBox(new Vector3(-1f, 0f, 0f), 0.3f, BoxFaces.None);
            AddPickProxy(closed.gameObject, new Vector3(1.012f, 0.612f, 0.512f));

            // Two bottles turned over: one pours down beside the cup, the other onto the closed tank's lid.
            Quaternion tipped = Quaternion.Euler(0f, 0f, 150f);
            (LiquidSlosh first, LiquidPour besidePour) = CreateLathe(
                new Vector3(0f, 0.35f, 0f) - tipped * new Vector3(0f, BottleHeight, 0f), 0.6f, BottleRadii(),
                BottleHeight);
            first.transform.rotation = tipped;
            (LiquidSlosh second, LiquidPour ontoPour) = CreateLathe(
                new Vector3(-1f, 0.55f, 0f) - tipped * new Vector3(0f, BottleHeight, 0f), 0.6f, BottleRadii(),
                BottleHeight);
            second.transform.rotation = tipped;
            yield return null;
            float asideStart = aside.LiquidVolume;
            float closedStart = closed.LiquidVolume;

            for (int frame = 0; frame < 120; frame++)
            {
                yield return null;
            }

            Assert.That(besidePour.PouredVolume, Is.GreaterThan(0f));
            Assert.That(ontoPour.PouredVolume, Is.GreaterThan(0f));
            Assert.AreEqual(0f, besidePour.DeliveredVolume, "nothing beside a cup goes into it");
            Assert.AreEqual(0f, ontoPour.DeliveredVolume, "a stream onto closed glass stops there");
            Assert.AreEqual(asideStart, aside.LiquidVolume, 1e-9f);
            Assert.AreEqual(closedStart, closed.LiquidVolume, 1e-9f);
        }

        [UnityTest]
        public IEnumerator Stream_IsDrawnFromTheNeckDown_OnlyWhilePouring()
        {
            (LiquidSlosh bottle, LiquidPour pour) = CreateLathe(Vector3.zero, 0.6f, BottleRadii(), BottleHeight);
            var line = new GameObject("Stream").AddComponent<LineRenderer>();
            _created.Add(line.gameObject);
            pour.Stream = line;
            yield return null;
            Assert.IsFalse(line.enabled, "upright: no stream");

            bottle.transform.rotation = Quaternion.Euler(0f, 0f, 140f);
            for (int frame = 0; frame < 10; frame++)
            {
                yield return null;
            }

            Assert.IsTrue(pour.IsPouring);
            Assert.IsTrue(line.enabled, "pouring: the stream is drawn");
            Assert.That(line.positionCount, Is.GreaterThanOrEqualTo(2));
            Vector3 neck = bottle.transform.TransformPoint(new Vector3(0f, BottleHeight, 0f));
            Assert.That(Vector3.Distance(line.GetPosition(0), neck), Is.LessThan(0.03f), "starts at the neck");
            Assert.That(line.GetPosition(line.positionCount - 1).y, Is.LessThan(line.GetPosition(0).y - 0.2f),
                "falls");
            Assert.That(line.widthMultiplier, Is.GreaterThanOrEqualTo(0.002f).And.LessThan(0.025f),
                "about as wide as the neck's jet");

            bottle.transform.rotation = Quaternion.identity;
            for (int frame = 0; frame < 60; frame++)
            {
                yield return null;
            }

            Assert.IsFalse(line.enabled, "upright again: the stream stops");
        }

        [UnityTest]
        public IEnumerator TankPouringThroughTwoOpenings_LosesWhatItPours()
        {
            // Open top and open +X side, 90 % full, tipped 30° towards +X: both openings spill at once.
            (LiquidSlosh slosh, LiquidPour pour) = CreateBox(Vector3.zero, 0.9f, BoxFaces.Top | BoxFaces.PositiveX);
            slosh.transform.rotation = Quaternion.Euler(0f, 0f, -30f);
            yield return null;
            float start = slosh.LiquidVolume + pour.PouredVolume;
            for (int frame = 0; frame < 180; frame++)
            {
                yield return null;
            }

            Assert.That(pour.PouredVolume, Is.GreaterThan(0.5f * start), "two openings pour most of it out");
            Assert.AreEqual(start - slosh.LiquidVolume, pour.PouredVolume, 1e-3f * start, "volume bookkeeping");
        }

        private static float[] CupRadii()
        {
            var radii = new float[LatheProfile.SampleCount];
            for (int i = 0; i < radii.Length; i++)
            {
                radii[i] = CupRadius;
            }

            return radii;
        }

        /// <summary>The bottle profile, built the same way as the Bottle asset (neck radius 1.2 cm).</summary>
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

        private (LiquidSlosh, LiquidPour) CreateLathe(Vector3 position, float fill, float[] radii, float height)
        {
            var profile = ScriptableObject.CreateInstance<LatheProfile>();
            _created.Add(profile);
            profile.SetShape(radii, height, 0.003f);

            // Built inactive so the configuration is complete before Awake/OnEnable run.
            var container = new GameObject("PourLathe");
            container.SetActive(false);
            container.transform.position = position;
            _created.Add(container);
            container.AddComponent<TankMotionState>();
            container.AddComponent<LatheTankVolume>().Profile = profile;
            var slosh = container.AddComponent<LiquidSlosh>();
            slosh.FillLevel01 = fill;
            var pour = container.AddComponent<LiquidPour>();
            container.SetActive(true);
            return (slosh, pour);
        }

        private (LiquidSlosh, LiquidPour) CreateBox(Vector3 position, float fill, BoxFaces openFaces)
        {
            var container = new GameObject("PourBox");
            container.SetActive(false);
            container.transform.position = position;
            _created.Add(container);
            container.AddComponent<TankMotionState>();
            container.AddComponent<BoxTankVolume>().OpenFaces = openFaces;
            var slosh = container.AddComponent<LiquidSlosh>();
            slosh.FillLevel01 = fill;
            var pour = container.AddComponent<LiquidPour>();
            container.SetActive(true);
            return (slosh, pour);
        }

        private static void AddPickProxy(GameObject container, Vector3 size, float centreHeight = 0f)
        {
            var proxy = new GameObject("PickProxy");
            proxy.layer = LayerMask.NameToLayer(TankDragController.PickLayerName);
            proxy.transform.SetParent(container.transform, false);
            var box = proxy.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = size;
            box.center = new Vector3(0f, centreHeight, 0f);
        }
    }
}
