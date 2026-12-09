using System;
using UnityEngine;

namespace EnhancedFishtanks.Tank
{
    /// <summary>
    /// Measures how a tank is moving, using nothing but its Transform, and publishes the result as an
    /// <see cref="ITankMotionSource"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the single owner of per-frame tank motion. Whatever moves the tank (mouse drag, scripted shake,
    /// animation, a parent object) runs first at execution order -300; this component runs at -200 and turns the
    /// new pose into velocity, filtered acceleration, angular velocity and an agitation envelope. The liquid (-100)
    /// and any agents in the tank (default order) then read the same numbers. No Rigidbody is needed or used.
    /// </para>
    /// <para>
    /// Motion is measured at <see cref="MeasurementPoint"/>, which should sit at the liquid centre. A tank that
    /// rotates about an off-centre pivot moves its liquid on an arc, and measuring the liquid centre's position
    /// directly captures that tangential and centripetal acceleration without any extra terms.
    /// </para>
    /// </remarks>
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    public sealed class TankMotionState : MonoBehaviour, ITankMotionSource
    {
        [Tooltip("Point at which motion is measured; place it at the liquid centre. Defaults to this transform.")]
        [SerializeField]
        private Transform _measurementPoint;

        [Tooltip("Shortest time (s) between two motion samples. Higher frame rates hold the values between samples.")]
        [SerializeField]
        private float _minimumSampleInterval = 1f / 240f;

        [Tooltip("Time constant (s) of the low-pass filter on linear and angular acceleration.")]
        [SerializeField]
        private float _accelerationSmoothing = 0.05f;

        [Tooltip("How much angular speed counts towards agitation, in (m/s²) per (rad/s).")]
        [SerializeField]
        private float _angularAgitationScale = 0.5f;

        [Tooltip("Time constant (s) with which agitation rises towards a larger input.")]
        [SerializeField]
        private float _agitationAttack = 0.03f;

        [Tooltip("Time constant (s) with which agitation decays towards a smaller input.")]
        [SerializeField]
        private float _agitationRelease = 0.6f;

        [Tooltip("Gizmo arrow length, in metres per m/s² of acceleration (and per m/s, rad/s for the other arrows).")]
        [SerializeField]
        private float _gizmoScale = 0.05f;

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
            // and the result is noise. Sampling at most every _minimumSampleInterval keeps a·h² well above it;
            // in between, the last values are held.
            _timeSinceSample += deltaTime;
            if (_timeSinceSample < _minimumSampleInterval)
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

            Vector3 linearAcceleration = LinearAcceleration;
            Vector3 angularAcceleration = AngularAcceleration;
            Vector3 unfilteredAcceleration = RawLinearAcceleration;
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
                float alpha = MotionMath.LowPassAlpha(sampleInterval, _accelerationSmoothing);
                linearAcceleration += alpha * (rawLinearAcceleration - linearAcceleration);
                angularAcceleration += alpha * (rawAngularAcceleration - angularAcceleration);
            }
            else
            {
                // Second sample: velocity is now known, acceleration needs one more sample.
                _historyFrames = 2;
            }

            // Agitation input (m/s²): linear acceleration plus angular speed scaled into the same units, so that
            // both shaking and spinning the tank count. The envelope makes it rise fast and decay slowly.
            float agitationInput = linearAcceleration.magnitude + _angularAgitationScale * angularVelocity.magnitude;
            float agitation = MotionMath.Envelope(Agitation, agitationInput, sampleInterval, _agitationAttack,
                _agitationRelease);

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

            MotionUpdated?.Invoke(this);
        }

        private void StorePose(Vector3 position, Quaternion rotation)
        {
            _previousPosition = position;
            _previousRotation = rotation;
        }

        private void OnValidate()
        {
            // 0 samples every frame (noisy above a few hundred fps); beyond 1/30 s the motion would visibly lag.
            _minimumSampleInterval = Mathf.Clamp(_minimumSampleInterval, 0f, 1f / 30f);
            // 0 disables smoothing; beyond 1 s the liquid would react to motion that ended long ago.
            _accelerationSmoothing = Mathf.Clamp(_accelerationSmoothing, 0f, 1f);
            // Negative would make spinning reduce agitation; above 10 rotation would swamp linear shaking.
            _angularAgitationScale = Mathf.Clamp(_angularAgitationScale, 0f, 10f);
            // A strictly positive attack keeps the envelope a filter rather than a copy of the raw signal.
            _agitationAttack = Mathf.Clamp(_agitationAttack, 0.001f, 1f);
            // Release must not be faster than attack, otherwise the envelope would favour calm over shaking.
            _agitationRelease = Mathf.Clamp(_agitationRelease, _agitationAttack, 10f);
            // Purely visual; keep the arrows a visible, finite length.
            _gizmoScale = Mathf.Clamp(_gizmoScale, 0.001f, 1f);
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
            Gizmos.DrawLine(origin, origin + LinearAcceleration * _gizmoScale);
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(origin, origin + LinearVelocity * _gizmoScale);
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(origin, origin + AngularVelocity * _gizmoScale);
        }
    }
}
