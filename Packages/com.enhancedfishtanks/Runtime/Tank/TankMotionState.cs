using System;
using UnityEngine;

namespace EnhancedFishtanks.Tank
{
    /// <summary>
    /// Measures how a tank is moving, using nothing but its Transform, and publishes the result as an
    /// <see cref="ITankMotionSource"/>.
    /// </summary>
    /// <remarks>
    /// Runs at -200: after whatever moves the tank (-300), before the liquid (-100) and fish (0). No Rigidbody.
    /// Motion is measured at <see cref="MeasurementPoint"/> (the liquid centre), which also captures the arc of a
    /// tank rotating about an off-centre pivot.
    /// </remarks>
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    [AddComponentMenu("Enhanced Fishtanks/Tank Motion State")]
    public sealed class TankMotionState : MonoBehaviour, ITankMotionSource
    {
        // Shortest time (s) between two motion samples; higher frame rates hold the values between samples.
        private const float MinimumSampleInterval = 1f / 240f;

        // Time constant (s) of the low-pass filter on linear and angular acceleration.
        private const float AccelerationSmoothing = 0.05f;

        // Agitation: how much angular speed counts, in (m/s²) per (rad/s), and the envelope's time constants (s) for
        // rising towards a larger input and decaying towards a smaller one.
        private const float AngularAgitationScale = 0.5f;
        private const float AgitationAttack = 0.03f;
        private const float AgitationRelease = 0.6f;

        // Gizmo arrow length, in metres per m/s² of acceleration (and per m/s, rad/s for the other arrows).
        private const float GizmoScale = 0.05f;

        [Tooltip("Point at which motion is measured; place it at the liquid centre. Defaults to this transform.")]
        [SerializeField]
        private Transform _measurementPoint;

        // Pose and rates from the previous sample, used for finite differences.
        private Vector3 _previousPosition;
        private Quaternion _previousRotation;
        private Vector3 _previousVelocity;
        private Vector3 _previousAngularVelocity;

        // Length (s) of the previous sample interval, i.e. the interval over which _previousVelocity was measured.
        private float _previousSampleInterval;

        // Time (s) accumulated since the last sample.
        private float _timeSinceSample;

        // 0 = no sample yet, 1 = one pose (no velocity), 2 = velocity known (acceleration from the next sample).
        private int _historyFrames;

        private bool _hasWarnedNonFinite;

        /// <inheritdoc />
        public Vector3 LinearVelocity { get; private set; }

        /// <inheritdoc />
        public Vector3 LinearAcceleration { get; private set; }

        /// <inheritdoc />
        public Vector3 AngularVelocity { get; private set; }

        /// <summary>
        /// Low-pass filtered angular acceleration, in rad/s², world space (axis × rate of change of angular speed).
        /// Not part of <see cref="ITankMotionSource"/>; the liquid uses it to couple tank rotation into slosh.
        /// </summary>
        public Vector3 AngularAcceleration { get; private set; }

        /// <inheritdoc />
        public float Agitation { get; private set; }

        /// <summary>
        /// Unfiltered change of <see cref="LinearVelocity"/> measured this frame (m/s), or zero when no new sample
        /// was taken this frame. Summed over frames it is exactly the total change in velocity, so dividing by the
        /// frame time gives an acceleration that loses no impulse and adds no filter lag (used to drive the slosh).
        /// Not part of <see cref="ITankMotionSource"/>.
        /// </summary>
        public Vector3 LinearVelocityChange { get; private set; }

        /// <summary>Unfiltered change of <see cref="AngularVelocity"/> measured this frame (rad/s), or zero.</summary>
        public Vector3 AngularVelocityChange { get; private set; }

        /// <summary>
        /// Unfiltered linear acceleration from the latest sample (m/s², world space), held between samples. Unlike
        /// <see cref="LinearAcceleration"/> it has no smoothing lag, so fast vibration (several hertz) keeps its full
        /// amplitude; the liquid uses its vertical part for the gravity it feels. Not part of
        /// <see cref="ITankMotionSource"/>.
        /// </summary>
        public Vector3 RawLinearAcceleration { get; private set; }

        /// <summary>The transform whose position and rotation are measured.</summary>
        public Transform MeasurementPoint => _measurementPoint != null ? _measurementPoint : transform;

        /// <summary>
        /// False during the first frames after enabling or <see cref="ResetMotion"/>, while there is not yet enough
        /// history to difference. All values read zero until then.
        /// </summary>
        public bool HasFullHistory => _historyFrames >= 2;

        /// <inheritdoc />
        public event Action<ITankMotionSource> MotionUpdated;

        /// <summary>
        /// Raised by <see cref="ResetMotion"/>, so components holding motion-driven state (such as the liquid
        /// slosh) can reset in step after a teleport.
        /// </summary>
        public event Action<TankMotionState> MotionReset;

        /// <summary>
        /// Forgets all motion history and zeroes every output. Call this after teleporting the tank, otherwise the
        /// jump is measured as a huge velocity and acceleration spike.
        /// </summary>
        public void ResetMotion()
        {
            _historyFrames = 0;
            _timeSinceSample = 0f;
            _previousSampleInterval = 0f;
            _previousVelocity = Vector3.zero;
            _previousAngularVelocity = Vector3.zero;
            LinearVelocity = Vector3.zero;
            LinearAcceleration = Vector3.zero;
            AngularVelocity = Vector3.zero;
            AngularAcceleration = Vector3.zero;
            Agitation = 0f;
            LinearVelocityChange = Vector3.zero;
            AngularVelocityChange = Vector3.zero;
            RawLinearAcceleration = Vector3.zero;
            MotionReset?.Invoke(this);
        }

        private void OnEnable()
        {
            // Whatever happened while disabled is not motion we measured; start fresh.
            ResetMotion();
        }

        private void Update()
        {
            // Velocity changes describe this frame only; they stay zero unless a new sample is taken below.
            LinearVelocityChange = Vector3.zero;
            AngularVelocityChange = Vector3.zero;

            float deltaTime = Time.deltaTime;
            if (!(deltaTime > 0f))
            {
                // Paused (timeScale 0) or a zero-length frame: rates are undefined, keep the last values.
                return;
            }

            Transform measured = MeasurementPoint;
            Vector3 position = measured.position;
            Quaternion rotation = measured.rotation;

            if (_historyFrames == 0)
            {
                // First frame: a single pose has no rate. Store it and report rest.
                StorePose(position, rotation);
                _historyFrames = 1;
                MotionUpdated?.Invoke(this);
                return;
            }

            // Acceleration is a second difference of positions, a·h² for a sample interval h. At editor frame rates
            // of several hundred fps that falls to the size of single-precision rounding in the position itself,
            // and the result is noise. Sampling at most every MinimumSampleInterval keeps a·h² well above it;
            // in between, the last values are held.
            _timeSinceSample += deltaTime;
            if (_timeSinceSample < MinimumSampleInterval)
            {
                MotionUpdated?.Invoke(this);
                return;
            }

            float sampleInterval = _timeSinceSample;
            _timeSinceSample = 0f;

            // Backward finite differences: v = Δx/h (m/s), ω from the sample-to-sample delta rotation (rad/s).
            Vector3 velocity = (position - _previousPosition) / sampleInterval;
            Vector3 angularVelocity =
                MotionMath.AngularVelocityFromRotations(_previousRotation, rotation, sampleInterval);

            Accelerations(velocity, angularVelocity, sampleInterval, out Vector3 linearAcceleration,
                out Vector3 angularAcceleration, out Vector3 unfilteredAcceleration);

            // Agitation input (m/s²): linear acceleration plus angular speed scaled into the same units, so that
            // both shaking and spinning the tank count. The envelope makes it rise fast and decay slowly.
            float agitationInput = linearAcceleration.magnitude + AngularAgitationScale * angularVelocity.magnitude;
            float agitation = MotionMath.Envelope(Agitation, agitationInput, sampleInterval, AgitationAttack,
                AgitationRelease);

            if (!MotionMath.IsFinite(velocity) || !MotionMath.IsFinite(angularVelocity) ||
                !MotionMath.IsFinite(linearAcceleration) || !MotionMath.IsFinite(angularAcceleration) ||
                !MotionMath.IsFinite(unfilteredAcceleration) ||
                !float.IsFinite(agitation))
            {
                // A NaN/∞ pose (or a numerically absurd jump) must never reach the liquid or the fish.
                if (!_hasWarnedNonFinite)
                {
                    Debug.LogWarning("TankMotionState measured a non-finite value; motion history was reset.", this);
                    _hasWarnedNonFinite = true;
                }

                ResetMotion();
                return;
            }

            Publish(position, rotation, velocity, angularVelocity, linearAcceleration, angularAcceleration,
                unfilteredAcceleration, agitation, sampleInterval);

            MotionUpdated?.Invoke(this);
        }

        /// <summary>
        /// This sample's accelerations: the smoothed linear and angular accelerations and the unfiltered linear one.
        /// They need two velocities, so until the second sample the previous values are kept.
        /// </summary>
        private void Accelerations(Vector3 velocity, Vector3 angularVelocity, float sampleInterval,
            out Vector3 linearAcceleration, out Vector3 angularAcceleration, out Vector3 unfilteredAcceleration)
        {
            linearAcceleration = LinearAcceleration;
            angularAcceleration = AngularAcceleration;
            unfilteredAcceleration = RawLinearAcceleration;
            if (_historyFrames >= 2)
            {
                // Each backward difference is the velocity at the MIDPOINT of its interval, so the two velocities
                // are (h_prev + h)/2 apart in time: a_raw = Δv / ((h_prev + h)/2). Dividing by h alone would bias
                // the result whenever frame times vary.
                float velocitySpacing = 0.5f * (_previousSampleInterval + sampleInterval);
                Vector3 rawLinearAcceleration = (velocity - _previousVelocity) / velocitySpacing;
                unfilteredAcceleration = rawLinearAcceleration;
                Vector3 rawAngularAcceleration = (angularVelocity - _previousAngularVelocity) / velocitySpacing;

                // a_raw is still noisy, so it is low-pass filtered with a frame-rate independent first-order
                // filter: a += α (a_raw − a), α = 1 − exp(−h/τ).
                float alpha = MotionMath.LowPassAlpha(sampleInterval, AccelerationSmoothing);
                linearAcceleration += alpha * (rawLinearAcceleration - linearAcceleration);
                angularAcceleration += alpha * (rawAngularAcceleration - angularAcceleration);
            }
            else
            {
                // Second sample: velocity is now known, acceleration needs one more sample.
                _historyFrames = 2;
            }
        }

        /// <summary>
        /// Stores this sample's (finite) motion in the public properties and keeps it for the next sample.
        /// </summary>
        private void Publish(Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 angularVelocity,
            Vector3 linearAcceleration, Vector3 angularAcceleration, Vector3 unfilteredAcceleration, float agitation,
            float sampleInterval)
        {
            // Exact velocity change since the previous sample. On the first sample with a velocity (history 2 just
            // reached) there is no earlier velocity to compare with, so no change is reported: a tank that is already
            // moving when enabled must not register a jolt.
            bool hadPreviousVelocity = _previousSampleInterval > 0f;
            LinearVelocityChange = hadPreviousVelocity ? velocity - _previousVelocity : Vector3.zero;
            AngularVelocityChange = hadPreviousVelocity ? angularVelocity - _previousAngularVelocity : Vector3.zero;

            LinearVelocity = velocity;
            AngularVelocity = angularVelocity;
            LinearAcceleration = linearAcceleration;
            RawLinearAcceleration = unfilteredAcceleration;
            AngularAcceleration = angularAcceleration;
            Agitation = Mathf.Max(0f, agitation);

            _previousVelocity = velocity;
            _previousAngularVelocity = angularVelocity;
            _previousSampleInterval = sampleInterval;
            StorePose(position, rotation);
        }

        private void StorePose(Vector3 position, Quaternion rotation)
        {
            _previousPosition = position;
            _previousRotation = rotation;
        }

        private void OnDrawGizmosSelected()
        {
            Vector3 origin = MeasurementPoint.position;

            // The measurement point itself (the assumed liquid centre).
            Gizmos.color = Color.white;
            Gizmos.DrawWireSphere(origin, 0.02f);

            if (!Application.isPlaying)
            {
                return;
            }

            // Red: filtered linear acceleration. Blue: velocity. Yellow: angular velocity axis (right-hand rule).
            Gizmos.color = Color.red;
            Gizmos.DrawLine(origin, origin + LinearAcceleration * GizmoScale);
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(origin, origin + LinearVelocity * GizmoScale);
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(origin, origin + AngularVelocity * GizmoScale);
        }
    }
}
