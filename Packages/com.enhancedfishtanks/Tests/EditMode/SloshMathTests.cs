using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks the modal slosh model: frequency sanity values, the quasi-static steady state (all modes together
    /// form the tilted plane s = −a/g), volume-neutral mode shapes, free decay with the expected exp(−ζωt)
    /// envelope, frame-rate independence, vertical acceleration, the published viscous damping formulas,
    /// amplitude-dependent damping, and heavily damped honey in a bottle.
    /// </summary>
    public class SloshMathTests
    {
        // A light damping ratio for the integrator tests (decay, frame-rate independence).
        private const float TestDampingRatio = 0.03f;

        // Default tank: 1.0 m long, 0.48 m of liquid (80 % of 0.6 m).
        private const float Length = 1f;
        private const float Depth = 0.48f;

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
        public void HigherModes_FollowDispersionRelation()
        {
            // ω² = g k tanh(kh), k = mπ/L. In deep water ω ∝ √m, so mode 3 is about √3 × faster.
            for (int i = 0; i < SloshMath.ModesPerAxis; i++)
            {
                int m = SloshMath.ModeNumber(i);
                float k = m * Mathf.PI / Length;
                float expected = Mathf.Sqrt(SloshMath.Gravity * k * (float)System.Math.Tanh(k * Depth));
                Assert.AreEqual(expected,
                    SloshMath.ModeFrequency(SloshMath.Gravity, SloshMath.ModeWavenumber(Length, m), Depth), 1e-3f);
            }

            Assert.AreEqual(new[] { 1, 3, 5, 7 }, new[]
            {
                SloshMath.ModeNumber(0), SloshMath.ModeNumber(1), SloshMath.ModeNumber(2), SloshMath.ModeNumber(3)
            });
        }

        [Test]
        public void ModeShapes_AreVolumeNeutral_AndOnlyOddModesAreForced()
        {
            const int samples = 4000;
            for (int m = 1; m <= 8; m++)
            {
                float integral = 0f;
                for (int s = 0; s < samples; s++)
                {
                    float x = -0.5f * Length + (s + 0.5f) * Length / samples;
                    integral += SloshMath.ModeShape(Length, m, x) * Length / samples;
                }

                // Every mode adds no volume: the sloshing surface always holds the same liquid.
                Assert.AreEqual(0f, integral, 1e-4f, $"mode {m}");
                Assert.AreEqual(m % 2 == 0, SloshMath.ModeForcingCoefficient(Length, m, Depth) == 0f, $"mode {m}");
            }
        }

        [Test]
        public void ConstantAcceleration_AllModesTogetherFormTheTiltedPlane()
        {
            // a = 2 m/s² for 10 s; the transient is damped with ζ = 0.3 (water's real damping would still ring).
            // Each mode settles at βₘ = Qₘ a / ωₘ² = 4La / (m²π²g), and together they form η = −(a/g)·x, so the
            // least-squares mean slope is −a/g.
            const float acceleration = 2f;
            float meanSlope = 0f;
            for (int i = 0; i < SloshMath.ModesPerAxis; i++)
            {
                int m = SloshMath.ModeNumber(i);
                float omega = SloshMath.ModeFrequency(SloshMath.Gravity, SloshMath.ModeWavenumber(Length, m), Depth);
                float q = SloshMath.ModeForcingCoefficient(Length, m, Depth);
                var state = new SloshModeState();
                for (int f = 0; f < 600; f++)
                {
                    SloshMath.StepMode(ref state, omega, 0.3f, q * acceleration, 1f / 60f);
                }

                float expected = 4f * Length * acceleration / (m * m * Mathf.PI * Mathf.PI * SloshMath.Gravity);
                Assert.AreEqual(expected, state.Amplitude, 0.01f * expected, $"mode {m}");
                meanSlope += state.Amplitude * SloshMath.ModeMeanSlopeFactor(Length, m);
            }

            float quasiStatic = -acceleration / SloshMath.Gravity;
            Assert.AreEqual(quasiStatic, meanSlope, 0.01f * Mathf.Abs(quasiStatic));
        }

        [Test]
        public void WaterPilesUpAtTheBack_WhenTheTankAcceleratesForward()
        {
            // Accelerating towards +x: the steady first-mode surface is higher at −x than at +x.
            float q = SloshMath.ModeForcingCoefficient(Length, 1, Depth);
            float omega = SloshMath.RectangularFrequency(Length, Depth);
            float amplitude = q * 2f / (omega * omega);
            float back = amplitude * SloshMath.ModeShape(Length, 1, -0.5f * Length);
            float front = amplitude * SloshMath.ModeShape(Length, 1, 0.5f * Length);
            Assert.That(back, Is.GreaterThan(0f));
            Assert.That(front, Is.LessThan(0f));
        }

        [Test]
        public void EffectiveGravity_ChangesFrequency_AndIsClamped()
        {
            float k = SloshMath.ModeWavenumber(Length, 1);
            float normal = SloshMath.ModeFrequency(SloshMath.EffectiveGravity(0f), k, Depth);
            float lifted = SloshMath.ModeFrequency(SloshMath.EffectiveGravity(SloshMath.Gravity), k, Depth);
            // Doubling gravity raises ω by √2.
            Assert.AreEqual(Mathf.Sqrt(2f) * normal, lifted, 1e-3f);

            Assert.AreEqual(SloshMath.MinimumGravityFraction * SloshMath.Gravity,
                SloshMath.EffectiveGravity(-2f * SloshMath.Gravity), 1e-4f);
            Assert.AreEqual(SloshMath.MaximumGravityFactor * SloshMath.Gravity,
                SloshMath.EffectiveGravity(10f * SloshMath.Gravity), 1e-4f);
        }

        [Test]
        public void FreeDecay_FollowsExpEnvelope()
        {
            // Release from β = 0.1 at rest and compare each positive peak with 0.1·exp(−ζωt).
            float omega = SloshMath.RectangularFrequency(Length, Depth);
            const float zeta = TestDampingRatio;
            const float dt = 1f / 240f;
            var state = new SloshModeState { Amplitude = 0.1f };

            float previous = state.Amplitude;
            float previousRate = 0f;
            int peaks = 0;
            for (int i = 1; i <= 240 * 20; i++)
            {
                SloshMath.StepMode(ref state, omega, zeta, 0f, dt);
                if (previousRate > 0f && state.Rate <= 0f && state.Amplitude > 0f)
                {
                    float t = i * dt;
                    float envelope = 0.1f * Mathf.Exp(-zeta * omega * t);
                    Assert.AreEqual(envelope, Mathf.Max(previous, state.Amplitude), 0.1f * envelope, $"peak at t={t:F2}");
                    peaks++;
                }

                previous = state.Amplitude;
                previousRate = state.Rate;
            }

            Assert.That(peaks, Is.GreaterThanOrEqualTo(10));
        }

        [Test]
        public void FrameRateIndependent_60vs144Hz()
        {
            // a = 2 m/s² for 0.5 s, then free motion until t = 2 s, at two frame rates.
            float omega = SloshMath.RectangularFrequency(Length, Depth);
            float q = SloshMath.ModeForcingCoefficient(Length, 1, Depth);
            float at60 = Simulate(60, omega, q, out float peak60);
            float at144 = Simulate(144, omega, q, out _);

            Assert.AreEqual(at60, at144, 0.02f * peak60);
        }

        [Test]
        public void SoftClamp_NeverExceedsLimit()
        {
            float limit = Mathf.Tan(35f * Mathf.Deg2Rad);
            for (float s = -50f; s <= 50f; s += 0.01f)
            {
                float clamped = SloshMath.SoftClampSlope(s, limit);
                Assert.That(Mathf.Abs(clamped), Is.LessThanOrEqualTo(limit));
                Assert.AreEqual(Mathf.Sign(s), Mathf.Sign(clamped == 0f ? s : clamped));
            }

            Assert.AreEqual(0.01f, SloshMath.SoftClampSlope(0.01f, limit), 1e-4f);
            Assert.AreEqual(1f, SloshMath.SoftLimitScale(0f, limit));
            Assert.That(SloshMath.SoftLimitScale(100f, 0.12f) * 100f, Is.LessThanOrEqualTo(0.12f));
        }

        [Test]
        public void KeuleganDamping_ReproducesPublishedValue()
        {
            // Bäuerlein & Avila (2021): water, w = 0.5 m, b = 0.05 m, h = 0.4 m, ω = 7.80 rad/s → γ₁ = 5.57·10⁻³.
            float zeta = SloshMath.RectangularViscousDamping(1e-6f, 0.5f, 0.05f, 0.4f, 7.80f);
            Assert.AreEqual(5.57e-3f, zeta, 0.02f * 5.57e-3f);
        }

        [Test]
        public void HigherModes_AreMoreViscouslyDamped()
        {
            // Short waves lose energy faster: the bulk term 2νk²/ω grows with k, and the boundary-layer term with √ω.
            const float honey = 2e-3f;
            float previous = 0f;
            for (int i = 0; i < SloshMath.ModesPerAxis; i++)
            {
                int m = SloshMath.ModeNumber(i);
                float k = SloshMath.ModeWavenumber(Length, m);
                float omega = SloshMath.ModeFrequency(SloshMath.Gravity, k, Depth);
                float zeta = SloshMath.RectangularViscousDamping(honey, Length, 0.5f, Depth, omega, m) +
                             SloshMath.BulkViscousDamping(honey, k, omega);
                Assert.That(zeta, Is.GreaterThan(previous), $"mode {m}");
                previous = zeta;
            }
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
            float omega = SloshMath.RectangularFrequency(Length, Depth);
            float water = SloshMath.RectangularViscousDamping(1e-6f, Length, 0.5f, Depth, omega);
            float oil = SloshMath.RectangularViscousDamping(9e-5f, Length, 0.5f, Depth, omega);
            float honey = SloshMath.RectangularViscousDamping(2e-3f, Length, 0.5f, Depth, omega);

            // Real water in a 1 m tank is very lightly damped (~0.001): linear theory alone rings for minutes.
            Assert.That(water, Is.InRange(5e-4f, 2e-3f));
            Assert.That(water, Is.LessThan(oil));
            Assert.That(oil, Is.LessThan(honey));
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

            var state = new SloshModeState { Amplitude = 0.1f };
            float deepestOvershoot = 0f;
            for (int i = 0; i < 240 * 3; i++)
            {
                SloshMath.StepMode(ref state, omega, zeta, 0f, 1f / 240f);
                deepestOvershoot = Mathf.Min(deepestOvershoot, state.Amplitude);
            }

            Assert.That(-deepestOvershoot, Is.LessThan(0.1f * 0.1f), "overshoot above 10 %");
            Assert.That(Mathf.Abs(state.Amplitude), Is.LessThan(1e-3f));
        }

        [Test]
        public void AmplitudeDamping_GrowsWithAmplitude_AndEnvelopeIsSteady()
        {
            Assert.AreEqual(0f, SloshMath.AmplitudeDamping(8f, 0f));
            Assert.AreEqual(8f * 0.1f, SloshMath.AmplitudeDamping(8f, 0.1f), 1e-6f);
            Assert.That(SloshMath.AmplitudeDamping(8f, 0.1f), Is.GreaterThan(SloshMath.AmplitudeDamping(8f, 0.02f)));

            // For β = A·cos(ωt), β̇ = −Aω·sin(ωt), the envelope is A at every phase.
            const float amplitude = 0.05f;
            const float omega = 5.29f;
            for (float phase = 0f; phase < 2f * Mathf.PI; phase += 0.3f)
            {
                var state = new SloshModeState
                {
                    Amplitude = amplitude * Mathf.Cos(phase),
                    Rate = -amplitude * omega * Mathf.Sin(phase)
                };
                Assert.AreEqual(amplitude, SloshMath.ModeEnvelope(state, omega), 1e-5f);
            }
        }

        [Test]
        public void AmplitudeDamping_KillsLargeSloshFasterThanSmall()
        {
            // With ζ(A) = ζ₀ + c·A/L, the first halving of a big slosh (12 cm at the wall of a 1 m tank) takes much
            // less time than the halving of a small one (5 mm), as in real tanks.
            float omega = SloshMath.RectangularFrequency(Length, Depth);
            Assert.That(HalvingTime(0.12f, omega), Is.LessThan(0.5f * HalvingTime(0.005f, omega)));
        }

        private static float HalvingTime(float startAmplitude, float omega)
        {
            const float baseDamping = 0.05f;
            const float coefficient = 8f;
            const float dt = 1f / 240f;
            var state = new SloshModeState { Amplitude = startAmplitude };
            float t = 0f;
            while (SloshMath.ModeEnvelope(state, omega) > 0.5f * startAmplitude && t < 60f)
            {
                float zeta = baseDamping + SloshMath.AmplitudeDamping(coefficient, SloshMath.ModeEnvelope(state, omega) / Length);
                SloshMath.StepMode(ref state, omega, zeta, 0f, dt);
                t += dt;
            }

            return t;
        }

        private static float Simulate(int frameRate, float omega, float forcingCoefficient, out float peak)
        {
            float dt = 1f / frameRate;
            var state = new SloshModeState();
            peak = 0f;
            for (int i = 0; i < frameRate * 2; i++)
            {
                float a = i < frameRate / 2 ? 2f : 0f;
                SloshMath.StepMode(ref state, omega, TestDampingRatio, forcingCoefficient * a, dt);
                peak = Mathf.Max(peak, Mathf.Abs(state.Amplitude));
            }

            return state.Amplitude;
        }
    }
}
