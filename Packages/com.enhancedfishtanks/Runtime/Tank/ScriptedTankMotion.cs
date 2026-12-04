using System;
using UnityEngine;

namespace EnhancedFishtanks.Tank
{
    /// <summary>
    /// Moves a tank along a deterministic, repeatable path: a single sharp impulse, a steady sine shake, or
    /// seeded smooth noise.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Used where a human with a mouse is not: automated tests, repeatable shots for the demo video, and the
    /// many-tank performance scene. Like the drag controller it only writes the Transform (execution order -300)
    /// and everything else measures that, so scripted and hand-made motion are treated identically downstream.
    /// Do not combine it with a <c>TankDragController</c> on the same tank; both would write the pose.
    /// </para>
    /// <para>
    /// All offsets are relative to the pose the tank had when <see cref="Play"/> was called (the base pose) and
    /// are expressed in the tank's local axes at that moment. Time advances with <see cref="Time.deltaTime"/>,
    /// so identical frame sequences and seeds give identical motion.
    /// </para>
    /// </remarks>
    [DefaultExecutionOrder(-300)]
    [DisallowMultipleComponent]
    public sealed class ScriptedTankMotion : MonoBehaviour
    {
        /// <summary>The shape of the scripted motion.</summary>
        public enum MotionMode
        {
            /// <summary>One smooth out-and-back move of fixed size and duration, then stop.</summary>
            Impulse,

            /// <summary>Independent sinusoidal oscillation per axis, until stopped.</summary>
            Sine,

            /// <summary>Seeded Perlin noise per axis, until stopped.</summary>
            Noise
        }

        [Tooltip("Which kind of motion to play.")]
        [SerializeField]
        private MotionMode _mode = MotionMode.Sine;

        [Tooltip("Start playing automatically when enabled.")]
        [SerializeField]
        private bool _playOnEnable = true;

        [Tooltip("Seed for Noise mode. The same seed always gives the same path.")]
        [SerializeField]
        private int _seed = 1;

        [Header("Impulse")]
        [Tooltip("Peak displacement of the impulse, in metres, in the tank's local axes.")]
        [SerializeField]
        private Vector3 _impulseDisplacement = new Vector3(0.1f, 0f, 0f);

        [Tooltip("Peak rotation of the impulse, in degrees about the tank's local axes (pitch, yaw, roll).")]
        [SerializeField]
        private Vector3 _impulseRotationDegrees = Vector3.zero;

        [Tooltip("Total time of the out-and-back impulse, in seconds.")]
        [SerializeField]
        private float _impulseDuration = 0.3f;

        [Header("Sine and Noise")]
        [Tooltip("Peak displacement per local axis, in metres.")]
        [SerializeField]
        private Vector3 _amplitude = new Vector3(0.05f, 0f, 0f);

        [Tooltip("Frequency per local axis, in Hz (for Noise: how fast the noise is traversed).")]
        [SerializeField]
        private Vector3 _frequency = new Vector3(1f, 1f, 1f);

        [Tooltip("Peak rotation per local axis, in degrees (pitch, yaw, roll).")]
        [SerializeField]
        private Vector3 _rotationAmplitudeDegrees = Vector3.zero;

        [Tooltip("Rotation frequency per local axis, in Hz.")]
        [SerializeField]
        private Vector3 _rotationFrequency = new Vector3(0.5f, 0.5f, 0.5f);

        [Tooltip("Time (s) over which Sine and Noise fade in from rest, avoiding a velocity jump at the start.")]
        [SerializeField]
        private float _fadeInDuration = 0.5f;

        private Vector3 _basePosition;
        private Quaternion _baseRotation;
        private float _time;
        private bool _isPlaying;

        // Per-channel offsets into the noise field, derived from the seed: 0–2 position, 3–5 rotation.
        private Vector3 _positionNoiseOffset;
        private Vector3 _rotationNoiseOffset;

        private TankMotionState _motionState;

        /// <summary>Raised when an <see cref="MotionMode.Impulse"/> has finished and the tank is back at rest.</summary>
        public event Action<ScriptedTankMotion> Finished;

        /// <summary>True while motion is playing.</summary>
        public bool IsPlaying => _isPlaying;

        /// <summary>Seconds since <see cref="Play"/>.</summary>
        public float ElapsedTime => _time;

        /// <summary>The kind of motion. Changing it takes effect at the next <see cref="Play"/>.</summary>
        public MotionMode Mode
        {
            get => _mode;
            set => _mode = value;
        }

        /// <summary>Seed for <see cref="MotionMode.Noise"/>. Changing it takes effect at the next <see cref="Play"/>.</summary>
        public int Seed
        {
            get => _seed;
            set => _seed = value;
        }

        /// <summary>Peak displacement per local axis for Sine and Noise, in metres.</summary>
        public Vector3 Amplitude
        {
            get => _amplitude;
            set => _amplitude = Vector3.Max(value, Vector3.zero);
        }

        /// <summary>Frequency per local axis for Sine and Noise, in Hz.</summary>
        public Vector3 Frequency
        {
            get => _frequency;
            set => _frequency = Vector3.Max(value, Vector3.zero);
        }

        /// <summary>Peak displacement of an impulse, in metres, local axes.</summary>
        public Vector3 ImpulseDisplacement
        {
            get => _impulseDisplacement;
            set => _impulseDisplacement = value;
        }

        /// <summary>Total duration of an impulse, in seconds.</summary>
        public float ImpulseDuration
        {
            get => _impulseDuration;
            set => _impulseDuration = Mathf.Max(value, MinimumImpulseDuration);
        }

        // Shorter than one 120 Hz frame and the impulse could be skipped entirely.
        private const float MinimumImpulseDuration = 1f / 120f;

        /// <summary>
        /// Starts the motion from the tank's current pose, which becomes the base pose. Restarting while playing
        /// begins again from the current pose.
        /// </summary>
        public void Play()
        {
            _basePosition = transform.position;
            _baseRotation = transform.rotation;
            _time = 0f;
            _positionNoiseOffset = new Vector3(SeedOffset(_seed, 0), SeedOffset(_seed, 1), SeedOffset(_seed, 2));
            _rotationNoiseOffset = new Vector3(SeedOffset(_seed, 3), SeedOffset(_seed, 4), SeedOffset(_seed, 5));
            _isPlaying = true;
        }

        /// <summary>
        /// Stops the motion.
        /// </summary>
        /// <param name="returnToBasePose">
        /// If true, the tank is put back on its base pose immediately. That is a teleport, so the tank's motion
        /// history is reset as well (when it has a <see cref="TankMotionState"/>).
        /// </param>
        public void Stop(bool returnToBasePose = true)
        {
            if (!_isPlaying)
            {
                return;
            }

            _isPlaying = false;
            if (returnToBasePose)
            {
                transform.SetPositionAndRotation(_basePosition, _baseRotation);
                if (_motionState != null)
                {
                    _motionState.ResetMotion();
                }
            }
        }

        private void Awake()
        {
            // Optional: used only to reset measured motion when Stop teleports the tank.
            _motionState = GetComponent<TankMotionState>();
        }

        private void OnEnable()
        {
            if (_playOnEnable)
            {
                Play();
            }
        }

        private void OnDisable()
        {
            Stop(returnToBasePose: false);
        }

        private void Update()
        {
            if (!_isPlaying)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
            if (!(deltaTime > 0f))
            {
                return;
            }

            _time += deltaTime;

            Vector3 offset;
            Vector3 rotationOffsetDegrees;

            switch (_mode)
            {
                case MotionMode.Impulse:
                    if (_time >= _impulseDuration)
                    {
                        // Done: land exactly on the base pose (the bump is zero there anyway).
                        transform.SetPositionAndRotation(_basePosition, _baseRotation);
                        _isPlaying = false;
                        Finished?.Invoke(this);
                        return;
                    }

                    // Bump b(t) = sin²(π t / T): 0 at both ends with zero slope, peak 1 at T/2. The peak
                    // acceleration is 2π²·D/T² (e.g. D = 0.1 m, T = 0.3 s gives about 22 m/s²).
                    float bump = Mathf.Sin(Mathf.PI * _time / _impulseDuration);
                    bump *= bump;
                    offset = _impulseDisplacement * bump;
                    rotationOffsetDegrees = _impulseRotationDegrees * bump;
                    break;

                case MotionMode.Sine:
                {
                    // xᵢ(t) = Aᵢ · sin(2π fᵢ t), faded in from rest.
                    float fade = FadeIn();
                    offset = fade * Vector3.Scale(_amplitude, SinePerAxis(_frequency, _time));
                    rotationOffsetDegrees =
                        fade * Vector3.Scale(_rotationAmplitudeDegrees, SinePerAxis(_rotationFrequency, _time));
                    break;
                }

                default:
                {
                    // xᵢ(t) = Aᵢ · (2·Perlin(oᵢ + fᵢ t) − 1): smooth, seeded, roughly within ±Aᵢ.
                    float fade = FadeIn();
                    offset = fade * Vector3.Scale(_amplitude, NoisePerAxis(_positionNoiseOffset, _frequency, _time));
                    rotationOffsetDegrees = fade * Vector3.Scale(_rotationAmplitudeDegrees,
                        NoisePerAxis(_rotationNoiseOffset, _rotationFrequency, _time));
                    break;
                }
            }

            transform.SetPositionAndRotation(
                _basePosition + _baseRotation * offset,
                _baseRotation * Quaternion.Euler(rotationOffsetDegrees));
        }

        /// <summary>Smoothstep from 0 to 1 over the fade-in time: zero value and zero slope at t = 0.</summary>
        private float FadeIn()
        {
            if (!(_fadeInDuration > 0f) || _time >= _fadeInDuration)
            {
                return 1f;
            }

            float s = _time / _fadeInDuration;
            return s * s * (3f - 2f * s);
        }

        private static Vector3 SinePerAxis(Vector3 frequency, float time)
        {
            const float twoPi = 2f * Mathf.PI;
            return new Vector3(
                Mathf.Sin(twoPi * frequency.x * time),
                Mathf.Sin(twoPi * frequency.y * time),
                Mathf.Sin(twoPi * frequency.z * time));
        }

        private static Vector3 NoisePerAxis(Vector3 offsets, Vector3 frequency, float time)
        {
            // Each axis walks along its own row of the 2D Perlin field; the second coordinate separates the rows.
            return new Vector3(
                2f * Mathf.PerlinNoise(offsets.x + frequency.x * time, offsets.x * 0.37f) - 1f,
                2f * Mathf.PerlinNoise(offsets.y + frequency.y * time, offsets.y * 0.37f) - 1f,
                2f * Mathf.PerlinNoise(offsets.z + frequency.z * time, offsets.z * 0.37f) - 1f);
        }

        /// <summary>
        /// A reproducible pseudo-random offset in [0, 256) for one noise channel, derived from the seed with an
        /// integer hash (multiply–xorshift avalanche, as in the MurmurHash3 finalizer). No allocation, no shared
        /// generator state.
        /// </summary>
        private static float SeedOffset(int seed, int channel)
        {
            unchecked
            {
                uint hash = (uint)seed * 0x9E3779B1u + (uint)(channel + 1) * 0x85EBCA77u;
                hash ^= hash >> 16;
                hash *= 0x7FEB352Du;
                hash ^= hash >> 15;
                hash *= 0x846CA68Bu;
                hash ^= hash >> 16;
                return (hash & 0xFFFFu) / 65536f * 256f;
            }
        }

        private void OnValidate()
        {
            // See MinimumImpulseDuration: a shorter impulse could fall between two frames.
            _impulseDuration = Mathf.Max(_impulseDuration, MinimumImpulseDuration);
            // Amplitudes and frequencies are magnitudes; a negative one would only flip the phase confusingly.
            _amplitude = Vector3.Max(_amplitude, Vector3.zero);
            _frequency = Vector3.Max(_frequency, Vector3.zero);
            _rotationAmplitudeDegrees = Vector3.Max(_rotationAmplitudeDegrees, Vector3.zero);
            _rotationFrequency = Vector3.Max(_rotationFrequency, Vector3.zero);
            // 0 disables the fade; beyond 10 s the motion would seem not to start at all.
            _fadeInDuration = Mathf.Clamp(_fadeInDuration, 0f, 10f);
        }

        private void OnDrawGizmosSelected()
        {
            // Orange box: the extent of the Sine/Noise displacement around the base (or current) position.
            Vector3 centre = _isPlaying ? _basePosition : transform.position;
            Quaternion rotation = _isPlaying ? _baseRotation : transform.rotation;
            Gizmos.matrix = Matrix4x4.TRS(centre, rotation, Vector3.one);
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 1f);
            Gizmos.DrawWireCube(Vector3.zero, 2f * _amplitude);
            if (_mode == MotionMode.Impulse)
            {
                Gizmos.DrawLine(Vector3.zero, _impulseDisplacement);
            }

            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
