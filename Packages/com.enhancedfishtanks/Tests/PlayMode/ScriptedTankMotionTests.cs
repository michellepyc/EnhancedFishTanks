using System.Collections;
using EnhancedFishtanks.Tank;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks that scripted tank motion is deterministic and does what each mode promises.
    /// </summary>
    public class ScriptedTankMotionTests
    {
        private readonly System.Collections.Generic.List<GameObject> _created =
            new System.Collections.Generic.List<GameObject>();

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
        public IEnumerator Noise_SameSeedGivesSamePath_DifferentSeedDoesNot()
        {
            ScriptedTankMotion a = CreateTank(ScriptedTankMotion.MotionMode.Noise, 42, Vector3.zero);
            ScriptedTankMotion b = CreateTank(ScriptedTankMotion.MotionMode.Noise, 42, Vector3.zero);
            ScriptedTankMotion c = CreateTank(ScriptedTankMotion.MotionMode.Noise, 7, Vector3.zero);

            float largestDifferenceToOtherSeed = 0f;
            float start = Time.time;
            while (Time.time - start < 1f)
            {
                yield return null;
                // Same seed, same frames: identical, not just close.
                Assert.AreEqual(a.transform.position, b.transform.position);
                largestDifferenceToOtherSeed = Mathf.Max(largestDifferenceToOtherSeed,
                    (a.transform.position - c.transform.position).magnitude);
            }

            Assert.That(largestDifferenceToOtherSeed, Is.GreaterThan(1e-3f));
        }

        [UnityTest]
        public IEnumerator Impulse_ReturnsExactlyToBase_AndRaisesFinished()
        {
            Vector3 basePosition = new Vector3(1f, 2f, 3f);
            ScriptedTankMotion motion = CreateTank(ScriptedTankMotion.MotionMode.Impulse, 1, basePosition);
            int finished = 0;
            motion.Finished += _ => finished++;

            float peak = 0f;
            float start = Time.time;
            while (Time.time - start < 0.6f)
            {
                yield return null;
                peak = Mathf.Max(peak, (motion.transform.position - basePosition).magnitude);
            }

            Assert.IsFalse(motion.IsPlaying);
            Assert.AreEqual(1, finished);
            Assert.AreEqual(basePosition, motion.transform.position);
            // The default impulse peaks at 0.1 m; frames rarely land exactly on the peak.
            Assert.That(peak, Is.GreaterThan(0.08f).And.LessThanOrEqualTo(0.1f + 1e-5f));
        }

        [UnityTest]
        public IEnumerator Sine_StaysWithinAmplitude_AndReachesIt()
        {
            ScriptedTankMotion motion = CreateTank(ScriptedTankMotion.MotionMode.Sine, 1, Vector3.zero);
            motion.Amplitude = new Vector3(0.05f, 0f, 0f);
            motion.Frequency = new Vector3(2f, 0f, 0f);

            float peak = 0f;
            float start = Time.time;
            while (Time.time - start < 1.5f)
            {
                yield return null;
                peak = Mathf.Max(peak, Mathf.Abs(motion.transform.position.x));
                Assert.AreEqual(0f, motion.transform.position.y, 1e-6f);
            }

            Assert.That(peak, Is.GreaterThan(0.045f).And.LessThanOrEqualTo(0.05f + 1e-5f));

            motion.Stop();
            Assert.AreEqual(Vector3.zero, motion.transform.position);
        }

        private ScriptedTankMotion CreateTank(ScriptedTankMotion.MotionMode mode, int seed, Vector3 position)
        {
            // Configure while inactive so OnEnable's Play() sees the final settings and base pose.
            var go = new GameObject("ScriptedTank");
            go.SetActive(false);
            go.transform.position = position;
            _created.Add(go);
            var motion = go.AddComponent<ScriptedTankMotion>();
            motion.Mode = mode;
            motion.Seed = seed;
            go.SetActive(true);
            return motion;
        }
    }
}
