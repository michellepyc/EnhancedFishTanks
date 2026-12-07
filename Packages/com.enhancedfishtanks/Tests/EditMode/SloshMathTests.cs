using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks the slosh model: frequency sanity values, the quasi-static steady state s = −a/g, free decay with the
    /// expected exp(−ζωt) envelope, frame-rate independence, the soft slope clamp, the published viscous damping
    /// formulas, amplitude-dependent damping, and heavily damped honey in a bottle.
    /// </summary>
    public class SloshMathTests
    {
        // A light damping ratio for the integrator tests (decay, frame-rate independence).
        private const float TestDampingRatio = 0.03f;

        [TestCase(1.0f, 0.48f, 5.29f)]
        [TestCase(0.5f, 0.48f, 7.83f)]
        public void RectangularFrequency_MatchesSanityValues(float length, float depth, float expected)
        {
            Assert.AreEqual(expected, SloshMath.RectangularFrequency(length, depth), 0.01f);
        }

        [Test]
        public void CylindricalFrequency_MatchesSanityValue()
        {
            Assert.AreEqual(21.24f, SloshMath.CylindricalFrequency(0.04f, 0.08f), 0.01f);
        }

        [Test]
        public void Frequency_ClampsDepthToFiveMillimetres()
        {
            Assert.AreEqual(SloshMath.RectangularFrequency(1f, 0.005f), SloshMath.RectangularFrequency(1f, 0f));
            Assert.That(SloshMath.RectangularFrequency(1f, 0f), Is.GreaterThan(0f));
        }

        [Test]
        public void ConstantAcceleration_SettlesAtQuasiStaticTilt()
        {
            // a = 2 m/s² for 10 s. Water's ζ = 0.03 would still ring after 10 s (e^(−0.03·5.29·10) ≈ 0.2), so this
            // test uses ζ = 0.3, where the transient has decayed by e^(−15.9).
            const float acceleration = 2f;
            float omega = SloshMath.RectangularFrequency(1f, 0.48f);
            var state = new SloshAxisState();
            for (int i = 0; i < 600; i++)
            {
                SloshMath.Step(ref state, omega, 0.3f, acceleration, 1f / 60f);
            }

            float expected = -acceleration / SloshMath.Gravity;
            Assert.AreEqual(expected, state.Slope, 0.01f * Mathf.Abs(expected));
        }

        [Test]
        public void FreeDecay_FollowsExpEnvelope()
        {
            // Release from s = 0.1 at rest and compare each positive peak with 0.1·exp(−ζωt).
            float omega = SloshMath.RectangularFrequency(1f, 0.48f);
            const float zeta = TestDampingRatio;
            const float dt = 1f / 240f;
            var state = new SloshAxisState { Slope = 0.1f };

            float previous = state.Slope;
            float previousRate = 0f;
            int peaks = 0;
            for (int i = 1; i <= 240 * 20; i++)
            {
                SloshMath.Step(ref state, omega, zeta, 0f, dt);
                // A positive peak: the rate crosses zero from above while the slope is positive.
                if (previousRate > 0f && state.SlopeRate <= 0f && state.Slope > 0f)
                {
                    float t = i * dt;
                    float envelope = 0.1f * Mathf.Exp(-zeta * omega * t);
                    Assert.AreEqual(envelope, Mathf.Max(previous, state.Slope), 0.1f * envelope, $"peak at t={t:F2}");
                    peaks++;
                }

                previous = state.Slope;
                previousRate = state.SlopeRate;
            }

            Assert.That(peaks, Is.GreaterThanOrEqualTo(10));
        }

        [Test]
        public void FrameRateIndependent_60vs144Hz()
        {
            // a = 2 m/s² for 0.5 s, then free motion until t = 2 s, at two frame rates.
            float omega = SloshMath.RectangularFrequency(1f, 0.48f);
            float at60 = Simulate(60, omega, out float peak60);
            float at144 = Simulate(144, omega, out _);

            Assert.AreEqual(at60, at144, 0.02f * peak60);
        }

        [Test]
        public void SoftClamp_NeverExceedsMaxSlope()
        {
            float maxSlope = Mathf.Tan(35f * Mathf.Deg2Rad);
            for (float s = -50f; s <= 50f; s += 0.01f)
            {
                float clamped = SloshMath.SoftClampSlope(s, maxSlope);
                Assert.That(Mathf.Abs(clamped), Is.LessThanOrEqualTo(maxSlope));
                Assert.AreEqual(Mathf.Sign(s), Mathf.Sign(clamped == 0f ? s : clamped));
            }

            // Small slopes pass through almost unchanged.
            Assert.AreEqual(0.01f, SloshMath.SoftClampSlope(0.01f, maxSlope), 1e-4f);
        }

        [Test]
        public void FirstModeOffset_MeetsWallsAtPlaneHeights_AddsNoVolume_AndIsBounded()
        {
            const float slope = 0.3f;
            const float half = 0.5f;

            // Zero at the centre, at both walls, and beyond them.
            Assert.AreEqual(0f, SloshMath.FirstModeOffset(slope, half, 0f), 1e-6f);
            Assert.AreEqual(0f, SloshMath.FirstModeOffset(slope, half, half), 1e-6f);
            Assert.AreEqual(0f, SloshMath.FirstModeOffset(slope, half, -half), 1e-6f);
            Assert.AreEqual(0f, SloshMath.FirstModeOffset(slope, half, 2f), 1e-6f);

            // Odd in x, so it integrates to zero across the tank: the curved surface holds the same volume.
            float integral = 0f;
            float largest = 0f;
            const int samples = 2000;
            for (int i = 0; i < samples; i++)
            {
                float x = -half + (i + 0.5f) * (2f * half / samples);
                float offset = SloshMath.FirstModeOffset(slope, half, x);
                integral += offset * (2f * half / samples);
                largest = Mathf.Max(largest, Mathf.Abs(offset));
            }

            Assert.AreEqual(0f, integral, 1e-5f);
            // Analytic maximum: at cos(πx/L) = 2/π, |δ| ≈ 0.1053·|s|·L.
            Assert.AreEqual(0.1053f * slope * 2f * half, largest, 1e-3f);
        }

        [Test]
        public void HeadroomClamp_KeepsHighestCornerInsideContainer()
        {
            // 1.0 × 0.5 m footprint, 80 % of 0.6 m: 0.12 m to the top.
            const float halfX = 0.5f;
            const float halfZ = 0.25f;
            const float headroom = 0.12f;
            for (float sx = -3f; sx <= 3f; sx += 0.1f)
            {
                for (float sz = -3f; sz <= 3f; sz += 0.1f)
                {
                    float x = sx;
                    float z = sz;
                    SloshMath.ClampSlopesToHeadroom(ref x, ref z, halfX, halfZ, headroom);
                    float rise = Mathf.Abs(x) * halfX + Mathf.Abs(z) * halfZ;
                    Assert.That(rise, Is.LessThanOrEqualTo(headroom + 1e-6f));
                    // Direction is preserved: only the magnitude shrinks.
                    Assert.That(x * sx, Is.GreaterThanOrEqualTo(0f));
                    Assert.That(z * sz, Is.GreaterThanOrEqualTo(0f));
                }
            }
        }

        [Test]
        public void HeadroomClamp_LeavesSmallSlopesAlmostUnchanged()
        {
            float x = 0.01f;
            float z = -0.005f;
            SloshMath.ClampSlopesToHeadroom(ref x, ref z, 0.5f, 0.25f, 0.12f);
            Assert.AreEqual(0.01f, x, 1e-4f);
            Assert.AreEqual(-0.005f, z, 1e-4f);

            float zeroX = 0f;
            float zeroZ = 0f;
            SloshMath.ClampSlopesToHeadroom(ref zeroX, ref zeroZ, 0.5f, 0.25f, 0.12f);
            Assert.AreEqual(0f, zeroX);
            Assert.AreEqual(0f, zeroZ);
        }

        [Test]
        public void KeuleganDamping_ReproducesPublishedValue()
        {
            // Bäuerlein & Avila (2021): water, w = 0.5 m, b = 0.05 m, h = 0.4 m, ω = 7.80 rad/s → γ₁ = 5.57·10⁻³.
            float zeta = SloshMath.RectangularViscousDamping(1e-6f, 0.5f, 0.05f, 0.4f, 7.80f);
            Assert.AreEqual(5.57e-3f, zeta, 0.02f * 5.57e-3f);
        }

        [Test]
        public void StephensDamping_ReachesDeepLiquidLimit()
        {
            // Deep liquid (h ≫ R): ζ → 0.83·√Re₁, Re₁ = ν / (g^½ R^(3/2)) (Dodge 2000, eq. 2.7b).
            const float nu = 1e-6f;
            const float radius = 0.04f;
            float expected = 0.83f * Mathf.Sqrt(nu / (Mathf.Sqrt(SloshMath.Gravity) * Mathf.Pow(radius, 1.5f)));
            Assert.AreEqual(expected, SloshMath.CylindricalViscousDamping(nu, radius, 10f * radius), 1e-5f);
        }

        [Test]
        public void ViscousDamping_OrdersLiquids_AndScalesWithRootViscosity()
        {
            float omega = SloshMath.RectangularFrequency(1f, 0.48f);
            float water = SloshMath.RectangularViscousDamping(1e-6f, 1f, 0.5f, 0.48f, omega);
            float oil = SloshMath.RectangularViscousDamping(9e-5f, 1f, 0.5f, 0.48f, omega);
            float honey = SloshMath.RectangularViscousDamping(2e-3f, 1f, 0.5f, 0.48f, omega);

            // Real water in a 1 m tank is very lightly damped (~0.001): linear theory alone rings for minutes.
            Assert.That(water, Is.InRange(5e-4f, 2e-3f));
            Assert.That(water, Is.LessThan(oil));
            Assert.That(oil, Is.LessThan(honey));
            // Boundary-layer damping scales exactly with √ν.
            Assert.AreEqual(Mathf.Sqrt(90f), oil / water, 1e-3f);
        }

        [Test]
        public void Honey_InBottle_IsHeavilyDamped()
        {
            // A 4 cm-radius bottle filled 7 cm deep with honey (ν ≈ 2e-3 m²/s): wall plus bulk damping ≈ 0.63, so a
            // release from rest overshoots by only a few percent. (In a 1 m tank honey is far less damped: the
            // contrast between liquids is a small-container effect.)
            const float radius = 0.04f;
            const float depth = 0.07f;
            const float honey = 2e-3f;
            float omega = SloshMath.CylindricalFrequency(radius, depth);
            float zeta = SloshMath.CylindricalViscousDamping(honey, radius, depth) +
                         SloshMath.BulkViscousDamping(honey, SloshMath.CylinderFirstModeRoot / radius, omega);
            Assert.That(zeta, Is.GreaterThan(0.5f));

            var state = new SloshAxisState { Slope = 0.1f };
            float deepestOvershoot = 0f;
            for (int i = 0; i < 240 * 3; i++)
            {
                SloshMath.Step(ref state, omega, zeta, 0f, 1f / 240f);
                deepestOvershoot = Mathf.Min(deepestOvershoot, state.Slope);
            }

            Assert.That(-deepestOvershoot, Is.LessThan(0.1f * 0.1f), "overshoot above 10 %");
            Assert.That(Mathf.Abs(state.Slope), Is.LessThan(1e-3f));
        }

        [Test]
        public void AmplitudeDamping_GrowsWithAmplitude_AndEnvelopeIsSteady()
        {
            Assert.AreEqual(0f, SloshMath.AmplitudeDamping(8f, 0f));
            Assert.AreEqual(8f * 0.5f * 0.2f, SloshMath.AmplitudeDamping(8f, 0.2f), 1e-6f);
            Assert.That(SloshMath.AmplitudeDamping(8f, 0.2f), Is.GreaterThan(SloshMath.AmplitudeDamping(8f, 0.05f)));

            // For s = A·cos(ωt), ṡ = −Aω·sin(ωt), the envelope is A at every phase.
            const float amplitude = 0.15f;
            const float omega = 5.29f;
            for (float phase = 0f; phase < 2f * Mathf.PI; phase += 0.3f)
            {
                var state = new SloshAxisState
                {
                    Slope = amplitude * Mathf.Cos(phase),
                    SlopeRate = -amplitude * omega * Mathf.Sin(phase)
                };
                Assert.AreEqual(amplitude, SloshMath.SlopeAmplitude(state, omega), 1e-5f);
            }
        }

        [Test]
        public void AmplitudeDamping_KillsLargeSloshFasterThanSmall()
        {
            // Envelope decay dA/dt = −ω·ζ(A)·A with ζ(A) = ζ₀ + c·A/2: the first halving from a big slosh takes much
            // less time than the halving of a small one, as in real tanks.
            float omega = SloshMath.RectangularFrequency(1f, 0.48f);
            float bigHalving = HalvingTime(0.24f, omega);
            float smallHalving = HalvingTime(0.01f, omega);
            Assert.That(bigHalving, Is.LessThan(0.5f * smallHalving));
        }

        private static float HalvingTime(float startAmplitude, float omega)
        {
            const float baseDamping = 0.05f;
            const float coefficient = 8f;
            const float dt = 1f / 240f;
            var state = new SloshAxisState { Slope = startAmplitude };
            float t = 0f;
            while (SloshMath.SlopeAmplitude(state, omega) > 0.5f * startAmplitude && t < 60f)
            {
                float zeta = baseDamping + SloshMath.AmplitudeDamping(coefficient, SloshMath.SlopeAmplitude(state, omega));
                SloshMath.Step(ref state, omega, zeta, 0f, dt);
                t += dt;
            }

            return t;
        }

        private static float Simulate(int frameRate, float omega, out float peak)
        {
            float dt = 1f / frameRate;
            var state = new SloshAxisState();
            peak = 0f;
            for (int i = 0; i < frameRate * 2; i++)
            {
                float a = i < frameRate / 2 ? 2f : 0f;
                SloshMath.Step(ref state, omega, TestDampingRatio, a, dt);
                peak = Mathf.Max(peak, Mathf.Abs(state.Slope));
            }

            return state.Slope;
        }
    }
}
