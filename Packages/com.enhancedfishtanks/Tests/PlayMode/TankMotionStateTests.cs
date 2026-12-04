using System;
using System.Collections;
using EnhancedFishtanks.Tank;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Drives a bare tank Transform along known trajectories and checks what <see cref="TankMotionState"/>
    /// measures from it.
    /// </summary>
    public class TankMotionStateTests
    {
        private GameObject _tank;
        private TankMotionState _motion;
        private PoseDriver _driver;

        [SetUp]
        public void SetUp()
        {
            _tank = new GameObject("TestTank");
            _driver = _tank.AddComponent<PoseDriver>();
            _motion = _tank.AddComponent<TankMotionState>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.Destroy(_tank);
        }

        [UnityTest]
        public IEnumerator ConstantAcceleration_IsMeasured()
        {
            // x(t) = ½ a t² along X.
            const float acceleration = 2f;
            _driver.Position = t => new Vector3(0.5f * acceleration * t * t, 0f, 0f);

            yield return WaitSeconds(1f);

            Assert.IsTrue(_motion.HasFullHistory);
            Assert.AreEqual(acceleration, _motion.LinearAcceleration.x, 0.05f * acceleration);
            Assert.AreEqual(0f, _motion.LinearAcceleration.y, 0.05f);
            Assert.AreEqual(0f, _motion.LinearAcceleration.z, 0.05f);
            Assert.That(_motion.Agitation, Is.GreaterThan(0.5f * acceleration));
        }

        [UnityTest]
        public IEnumerator ConstantVelocity_HasNoAcceleration_AndSettlesWhenStopped()
        {
            const float speed = 1.5f;
            _driver.Position = t => new Vector3(0f, 0f, speed * t);

            yield return WaitSeconds(0.5f);

            Assert.AreEqual(speed, _motion.LinearVelocity.z, 0.01f * speed);
            Assert.That(_motion.LinearAcceleration.magnitude, Is.LessThan(0.1f));

            // Stop dead and wait well beyond the smoothing and release time constants.
            _driver.enabled = false;
            yield return WaitSeconds(4f);

            Assert.That(_motion.LinearVelocity.magnitude, Is.LessThan(1e-4f));
            Assert.That(_motion.LinearAcceleration.magnitude, Is.LessThan(0.01f));
            Assert.That(_motion.Agitation, Is.LessThan(0.05f));
        }

        [UnityTest]
        public IEnumerator Rotation_GivesAngularVelocity_AndRaisesEvent()
        {
            int updates = 0;
            _motion.MotionUpdated += _ => updates++;

            // 90 °/s about world Y.
            _driver.Rotation = t => Quaternion.AngleAxis(90f * t, Vector3.up);

            yield return WaitSeconds(0.5f);

            Assert.AreEqual(Mathf.PI / 2f, _motion.AngularVelocity.y, 0.01f * Mathf.PI / 2f);
            Assert.AreEqual(0f, _motion.AngularVelocity.x, 1e-3f);
            Assert.That(updates, Is.GreaterThan(5));
        }

        [UnityTest]
        public IEnumerator ResetMotion_ZeroesOutputs_AndIgnoresTeleport()
        {
            int resets = 0;
            _motion.MotionReset += _ => resets++;
            yield return WaitSeconds(0.1f);

            // Teleport 100 m and reset in the same frame: no spike may be reported.
            _tank.transform.position = new Vector3(100f, 0f, 0f);
            _motion.ResetMotion();
            yield return WaitSeconds(0.1f);

            Assert.AreEqual(1, resets);
            Assert.That(_motion.LinearVelocity.magnitude, Is.LessThan(1e-4f));
            Assert.That(_motion.LinearAcceleration.magnitude, Is.LessThan(1e-4f));
        }

        private static IEnumerator WaitSeconds(float seconds)
        {
            float start = Time.time;
            while (Time.time - start < seconds)
            {
                yield return null;
            }
        }

        /// <summary>
        /// Moves its transform along a function of elapsed time. It runs before <see cref="TankMotionState"/>,
        /// as the drag controller and scripted motion do, so each pose is measured in the frame it is set, with
        /// the same frame time that produced it.
        /// </summary>
        [DefaultExecutionOrder(-300)]
        private sealed class PoseDriver : MonoBehaviour
        {
            public Func<float, Vector3> Position;
            public Func<float, Quaternion> Rotation;
            private float _elapsed;

            private void Update()
            {
                _elapsed += Time.deltaTime;
                if (Position != null)
                {
                    transform.position = Position(_elapsed);
                }

                if (Rotation != null)
                {
                    transform.rotation = Rotation(_elapsed);
                }
            }
        }
    }
}
