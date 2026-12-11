using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks one axis of sloshing modes: under steady acceleration every mode settles where its spring balances the
    /// push, the large-amplitude damping makes a big slosh die faster, and clearing puts the modes at rest.
    /// </summary>
    public class SloshAxisTests
    {
        private const float Step = 1f / 60f;

        [Test]
        public void SteadyAcceleration_SettlesEveryModeAtForcingOverFrequencySquared()
        {
            var axis = new SloshAxis();
            for (int i = 0; i < axis.Count; i++)
            {
                axis.SetMode(i, 4f + 2f * i, 0.3f, 0.5f / (i + 1));
            }

            const float acceleration = 2f;
            for (int frame = 0; frame < 600; frame++)
            {
                axis.Advance(acceleration, 0f, 0f, 1f, Step);
            }

            // β̈ = Q·a − 2ζωβ̇ − ω²β, so at rest β = Q·a/ω².
            for (int i = 0; i < axis.Count; i++)
            {
                float frequency = axis.Frequency(i);
                float expected = 0.5f / (i + 1) * acceleration / (frequency * frequency);
                Assert.AreEqual(expected, axis.Amplitude(i), 1e-4f, $"mode {i}");
            }
        }

        [Test]
        public void LargeAmplitudeDamping_KillsABigSloshFaster()
        {
            SloshAxis linear = Kicked(0f);
            SloshAxis breaking = Kicked(8f);
            for (int frame = 0; frame < 60; frame++)
            {
                linear.Advance(0f, 0.02f, 0f, 0.1f, Step);
                breaking.Advance(0f, 0.02f, 8f, 0.1f, Step);
            }

            float linearSize = Envelope(linear);
            float breakingSize = Envelope(breaking);
            Assert.That(breakingSize, Is.LessThan(0.5f * linearSize), $"{breakingSize} vs {linearSize}");
        }

        [Test]
        public void Clear_PutsEveryModeAtRest()
        {
            SloshAxis axis = Kicked(0f);
            Assert.That(Mathf.Abs(axis.Amplitude(0)), Is.GreaterThan(0f));
            axis.Clear();
            for (int i = 0; i < axis.Count; i++)
            {
                Assert.AreEqual(0f, axis.Amplitude(i));
            }

            Assert.IsTrue(axis.IsFinite);
        }

        /// <summary>A 0.1 m axis whose first mode was pushed hard for a short moment.</summary>
        private static SloshAxis Kicked(float amplitudeDamping)
        {
            var axis = new SloshAxis();
            axis.SetMode(0, 15f, 0f, 1f);
            for (int frame = 0; frame < 6; frame++)
            {
                axis.Advance(20f, 0.02f, amplitudeDamping, 0.1f, Step);
            }

            return axis;
        }

        /// <summary>Size of the first mode's swing, √(β² + (β̇/ω)²), from its amplitude now and a step later.</summary>
        private static float Envelope(SloshAxis axis)
        {
            float before = axis.Amplitude(0);
            axis.Advance(0f, 0f, 0f, 0.1f, 1e-4f);
            float rate = (axis.Amplitude(0) - before) / 1e-4f;
            float scaled = rate / axis.Frequency(0);
            return Mathf.Sqrt(before * before + scaled * scaled);
        }
    }
}
