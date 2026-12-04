using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks the motion math that turns Transform poses into angular velocity, frame-rate independent smoothing
    /// and the agitation envelope.
    /// </summary>
    public class MotionMathTests
    {
        private const float AngularTolerance = 1e-3f; // rad/s

        [Test]
        public void AngularVelocity_NinetyDegreesPerSecondAboutY()
        {
            const float dt = 1f / 60f;
            // 90 °/s for one 60 Hz frame is a 1.5° step.
            Quaternion previous = Quaternion.identity;
            Quaternion current = Quaternion.AngleAxis(90f * dt, Vector3.up);

            Vector3 omega = MotionMath.AngularVelocityFromRotations(previous, current, dt);

            Assert.AreEqual(0f, omega.x, AngularTolerance);
            Assert.AreEqual(Mathf.PI / 2f, omega.y, AngularTolerance);
            Assert.AreEqual(0f, omega.z, AngularTolerance);
        }

        [Test]
        public void AngularVelocity_StaysAccurateForTinyHighFrameRateSteps()
        {
            // 90 °/s at 2000 fps is a 0.045° step, where acos(w) would round to zero in single precision.
            const float dt = 1f / 2000f;
            Quaternion previous = Quaternion.Euler(10f, 20f, 0f);
            Quaternion current = Quaternion.AngleAxis(90f * dt, Vector3.up) * previous;

            Vector3 omega = MotionMath.AngularVelocityFromRotations(previous, current, dt);

            Assert.AreEqual(Mathf.PI / 2f, omega.y, 0.01f * Mathf.PI / 2f);
        }

        [Test]
        public void AngularVelocity_WrapsShortWayRound()
        {
            const float dt = 1f / 60f;
            // Yaw 350° -> 10° is a +20° step, never a -340° one.
            Quaternion previous = Quaternion.Euler(0f, 350f, 0f);
            Quaternion current = Quaternion.Euler(0f, 10f, 0f);

            Vector3 omega = MotionMath.AngularVelocityFromRotations(previous, current, dt);

            Assert.AreEqual(20f * Mathf.Deg2Rad / dt, omega.y, AngularTolerance);
            Assert.AreEqual(0f, omega.x, AngularTolerance);
            Assert.AreEqual(0f, omega.z, AngularTolerance);
        }

        [Test]
        public void AngularVelocity_WrapsWhenQuaternionSignFlips()
        {
            const float dt = 1f / 60f;
            // -q is the same rotation as q; the result must not change.
            Quaternion previous = Quaternion.Euler(0f, 350f, 0f);
            Quaternion current = Quaternion.Euler(0f, 10f, 0f);
            Quaternion negated = new Quaternion(-current.x, -current.y, -current.z, -current.w);

            Vector3 omega = MotionMath.AngularVelocityFromRotations(previous, negated, dt);

            Assert.AreEqual(20f * Mathf.Deg2Rad / dt, omega.y, AngularTolerance);
        }

        [Test]
        public void AngularVelocity_IdentityGivesZero()
        {
            Assert.AreEqual(Vector3.zero,
                MotionMath.AngularVelocityFromRotations(Quaternion.identity, Quaternion.identity, 1f / 60f));

            Quaternion tilted = Quaternion.Euler(30f, 45f, 10f);
            Assert.AreEqual(Vector3.zero, MotionMath.AngularVelocityFromRotations(tilted, tilted, 1f / 60f));
        }

        [Test]
        public void AngularVelocity_NonPositiveDeltaTimeGivesZero()
        {
            Quaternion current = Quaternion.AngleAxis(10f, Vector3.right);
            Assert.AreEqual(Vector3.zero, MotionMath.AngularVelocityFromRotations(Quaternion.identity, current, 0f));
            Assert.AreEqual(Vector3.zero, MotionMath.AngularVelocityFromRotations(Quaternion.identity, current, -1f));
        }

        [Test]
        public void LowPassAlpha_IsFrameRateIndependent()
        {
            // Filter a unit step for 0.5 s with τ = 0.2 s at 30 Hz and at 144 Hz. The exact continuous answer is
            // 1 - exp(-2.5) ≈ 0.918; both rates must land within 1% of each other.
            const float timeConstant = 0.2f;
            const float duration = 0.5f;

            float at30 = FilterStep(1f / 30f, Mathf.RoundToInt(duration * 30f), timeConstant);
            float at144 = FilterStep(1f / 144f, Mathf.RoundToInt(duration * 144f), timeConstant);

            Assert.AreEqual(at30, at144, 0.01f * at30);
            Assert.AreEqual(1f - Mathf.Exp(-duration / timeConstant), at144, 1e-3f);
        }

        [Test]
        public void LowPassAlpha_EdgeCases()
        {
            Assert.AreEqual(0f, MotionMath.LowPassAlpha(0f, 0.1f));
            Assert.AreEqual(1f, MotionMath.LowPassAlpha(1f / 60f, 0f));
            float alpha = MotionMath.LowPassAlpha(1f / 60f, 0.05f);
            Assert.That(alpha, Is.GreaterThan(0f).And.LessThan(1f));
        }

        [Test]
        public void Envelope_RisesWithinThreeAttackTimeConstants()
        {
            const float attack = 0.03f;
            const float release = 0.6f;
            const float dt = 1f / 600f;
            int steps = Mathf.RoundToInt(3f * attack / dt);

            float value = 0f;
            for (int i = 0; i < steps; i++)
            {
                value = MotionMath.Envelope(value, 1f, dt, attack, release);
            }

            // After 3τ a first-order system has covered 1 - e^-3 ≈ 95% of a step.
            Assert.That(value, Is.GreaterThanOrEqualTo(0.95f - 1e-4f));
        }

        [Test]
        public void Envelope_FallsWithinThreeReleaseTimeConstants_AndSlowerThanItRises()
        {
            const float attack = 0.03f;
            const float release = 0.6f;
            const float dt = 1f / 600f;

            // After 3τ_attack of release the envelope must still be high: it decays slowly.
            float value = 1f;
            int attackSteps = Mathf.RoundToInt(3f * attack / dt);
            for (int i = 0; i < attackSteps; i++)
            {
                value = MotionMath.Envelope(value, 0f, dt, attack, release);
            }

            Assert.That(value, Is.GreaterThan(0.8f));

            // After 3τ_release in total it must have fallen to about 5% of the peak.
            int releaseSteps = Mathf.RoundToInt(3f * release / dt) - attackSteps;
            for (int i = 0; i < releaseSteps; i++)
            {
                value = MotionMath.Envelope(value, 0f, dt, attack, release);
            }

            Assert.That(value, Is.LessThanOrEqualTo(0.05f + 1e-4f));
            Assert.That(value, Is.GreaterThanOrEqualTo(0f));
        }

        /// <summary>Response of the low-pass filter to a unit step after a number of equal steps.</summary>
        private static float FilterStep(float dt, int steps, float timeConstant)
        {
            float value = 0f;
            float alpha = MotionMath.LowPassAlpha(dt, timeConstant);
            for (int i = 0; i < steps; i++)
            {
                value += alpha * (1f - value);
            }

            return value;
        }
    }
}
