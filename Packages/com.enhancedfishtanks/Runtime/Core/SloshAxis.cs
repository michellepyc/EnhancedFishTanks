using System;
using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// The sloshing modes along one horizontal axis of a container: each mode's state and, for the current frame,
    /// its natural frequency, viscous damping ratio and forcing coefficient. Nothing is allocated after construction.
    /// </summary>
    public sealed class SloshAxis
    {
        private readonly SloshModeState[] _modes = new SloshModeState[SloshMath.ModesPerAxis];
        private readonly float[] _frequency = new float[SloshMath.ModesPerAxis];
        private readonly float[] _viscousDamping = new float[SloshMath.ModesPerAxis];
        private readonly float[] _forcing = new float[SloshMath.ModesPerAxis];

        /// <summary>Number of modes on the axis (<see cref="SloshMath.ModesPerAxis"/>).</summary>
        public int Count => _modes.Length;

        /// <summary>Amplitude β (m) of mode <paramref name="index"/>.</summary>
        public float Amplitude(int index)
        {
            return _modes[index].Amplitude;
        }

        /// <summary>This frame's natural angular frequency ω (rad/s) of mode <paramref name="index"/>.</summary>
        public float Frequency(int index)
        {
            return _frequency[index];
        }

        /// <summary>True when every mode's state is finite.</summary>
        public bool IsFinite
        {
            get
            {
                foreach (SloshModeState mode in _modes)
                {
                    if (!mode.IsFinite)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        /// <summary>Sets this frame's constants of mode <paramref name="index"/>.</summary>
        /// <param name="index">Mode index, 0 to <see cref="Count"/> − 1.</param>
        /// <param name="frequency">ω (rad/s).</param>
        /// <param name="viscousDamping">Physical viscous damping ratio ζ.</param>
        /// <param name="forcing">Forcing coefficient Q (dimensionless): β̈ responds to Q·a.</param>
        public void SetMode(int index, float frequency, float viscousDamping, float forcing)
        {
            _frequency[index] = frequency;
            _viscousDamping[index] = viscousDamping;
            _forcing[index] = forcing;
        }

        /// <summary>
        /// Advances every mode by <paramref name="deltaTime"/> under the horizontal acceleration
        /// <paramref name="acceleration"/>: β̈ + 2ζωβ̇ + ω²β = Q·a, with ζ the viscous damping plus
        /// <paramref name="residualDamping"/> plus the large-amplitude term from the wave height at the wall.
        /// </summary>
        /// <param name="acceleration">Driving acceleration along the axis (m/s²).</param>
        /// <param name="residualDamping">Damping ratio added to every mode.</param>
        /// <param name="amplitudeDamping">Coefficient c of <see cref="SloshDamping.LargeAmplitude"/>.</param>
        /// <param name="length">Surface length along the axis (m).</param>
        /// <param name="deltaTime">Time to advance (s).</param>
        public void Advance(float acceleration, float residualDamping, float amplitudeDamping, float length,
            float deltaTime)
        {
            // The wave height at the wall is bounded by the sum of the mode envelopes, which do not flicker through
            // zero each swing.
            float wallHeight = 0f;
            for (int i = 0; i < _modes.Length; i++)
            {
                wallHeight += SloshMath.ModeEnvelope(_modes[i], _frequency[i]);
            }

            float largeAmplitude = SloshDamping.LargeAmplitude(amplitudeDamping, wallHeight / Mathf.Max(length, 1e-4f));
            for (int i = 0; i < _modes.Length; i++)
            {
                float damping = Mathf.Clamp(_viscousDamping[i] + residualDamping + largeAmplitude, 0f,
                    SloshMath.MaximumDampingRatio);
                SloshIntegrator.Step(ref _modes[i], _frequency[i], damping, _forcing[i] * acceleration, deltaTime);
            }
        }

        /// <summary>Puts every mode at rest.</summary>
        public void Clear()
        {
            Array.Clear(_modes, 0, _modes.Length);
        }
    }
}
