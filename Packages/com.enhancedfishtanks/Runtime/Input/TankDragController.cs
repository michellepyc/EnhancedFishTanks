using EnhancedFishtanks.Tank;
using UnityEngine;

namespace EnhancedFishtanks.Input
{
    /// <summary>
    /// Lets the user pick up, shake and tilt a tank with the mouse. The tank follows the pointer through damped
    /// springs, so quick flicks produce the overshoot and sharp accelerations that make the liquid slosh.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is an optional input component for demos. It only writes the tank's Transform (execution order -300);
    /// everything downstream (<see cref="TankMotionState"/>, the liquid, the fish) measures that Transform and has
    /// no idea a mouse was involved. A scripted motion or an animation can replace it without other changes.
    /// </para>
    /// <para>
    /// Left drag: a ray against the pick layers grabs the tank (a trigger collider on a <c>PickProxy</c> child).
    /// The target point then slides on a camera-facing plane through the grab point, and the tank position follows
    /// with a per-axis damped spring, a = k(target − x) − c·v.
    /// Right drag: pitch and roll targets follow the mouse (degrees per pixel, clamped), about the camera's
    /// horizontal right and forward axes, through a rotational spring with the same feel. On release the tilt
    /// springs back; the position stays where it was dropped.
    /// Arrow keys: tilt the selected tank (the one last clicked with either button; clicking empty space clears
    /// the selection) at a steady rate, with the same mapping as a right-drag (up pitches the top away from the
    /// camera, right rolls the right side down). A key tilt stays when the keys are released.
    /// Both tilts are limited to <c>Max Tilt Degrees</c> between the tank's up axis and vertical, measured from
    /// vertical rather than from the pose a drag started in, so repeated tilts cannot add up past the limit.
    /// R: return to the pose the tank had when this component was enabled.
    /// </para>
    /// <para>
    /// While nobody is dragging and the springs have settled, the controller stops writing the Transform, so the
    /// editor or other scripts can move the tank freely; the next grab starts from wherever it is then.
    /// </para>
    /// </remarks>
    [DefaultExecutionOrder(-300)]
    [DisallowMultipleComponent]
    public sealed class TankDragController : MonoBehaviour
    {
        /// <summary>Name of the layer that pick-proxy trigger colliders live on.</summary>
        public const string PickLayerName = "TankPick";

        // Below these the springs count as settled (m, m/s, degrees, degrees/s).
        private const float SettledDistance = 1e-4f;
        private const float SettledSpeed = 1e-3f;
        private const float SettledAngle = 1e-3f;
        private const float SettledAngularSpeed = 1e-2f;

        [Tooltip("Camera used for picking and the drag plane. Empty: the camera tagged MainCamera, found once.")]
        [SerializeField]
        private Camera _camera;

        [Tooltip("Layers whose (trigger) colliders can be clicked to grab this tank.")]
        [SerializeField]
        private LayerMask _pickLayers;

        [Tooltip("Longest pick ray, in metres.")]
        [SerializeField]
        private float _maxPickDistance = 100f;

        [Tooltip("Spring stiffness k, in 1/s² (acceleration per metre, or per degree, of error).")]
        [SerializeField]
        private float _springStiffness = 150f;

        [Tooltip("Damping ratio ζ. Below 1 the tank overshoots and wobbles, which makes a good shake.")]
        [SerializeField]
        private float _dampingRatio = 0.35f;

        [Tooltip("Longest integration sub-step, in seconds.")]
        [SerializeField]
        private float _maxSubstep = 1f / 240f;

        [Tooltip("Tilt per pixel of right-drag, in degrees.")]
        [SerializeField]
        private float _tiltDegreesPerPixel = 0.3f;

        [Tooltip("Largest angle between the tank's up axis and vertical, in degrees.")]
        [SerializeField]
        private float _maxTiltDegrees = 50f;

        [Tooltip("Tilt rate while an arrow key is held (selected tank only), in degrees per second.")]
        [SerializeField]
        private float _keyTiltDegreesPerSecond = 60f;

        [Tooltip("Region the tank may be dragged within, relative to its home position (metres).")]
        [SerializeField]
        private Bounds _dragBounds = new Bounds(Vector3.zero, new Vector3(3f, 2f, 2f));

        private TankMotionState _motionState;
        private bool _hasLoggedMissingCamera;

        // Pose to return to on R.
        private Vector3 _homePosition;
        private Quaternion _homeRotation;

        // Position spring: state x, v and target, in world space.
        private Vector3 _position;
        private Vector3 _velocity;
        private Vector3 _positionTarget;

        // Tilt spring: (pitch, roll) in degrees about _pitchAxis and _rollAxis, applied on top of _restRotation.
        private Vector2 _tilt;
        private Vector2 _tiltVelocity;
        private Vector2 _tiltTarget;
        private Vector3 _pitchAxis = Vector3.right;
        private Vector3 _rollAxis = Vector3.forward;
        private Quaternion _restRotation;

        // Drag state.
        private bool _isDraggingPosition;
        private bool _isTilting;
        private Plane _dragPlane;
        private Vector3 _grabOffset;
        private Vector2 _lastPointer;
        private bool _isActive;
        private bool _isSelected;

        /// <summary>True while the tank is held with the left mouse button.</summary>
        public bool IsDraggingPosition => _isDraggingPosition;

        /// <summary>True while the tank is being tilted with the right mouse button.</summary>
        public bool IsTilting => _isTilting;

        /// <summary>True if this tank was the last one clicked, so the arrow keys tilt it.</summary>
        public bool IsSelected => _isSelected;

        /// <summary>The camera used for picking.</summary>
        public Camera Camera
        {
            get => _camera;
            set => _camera = value;
        }

        /// <summary>
        /// Returns the tank to its home pose immediately and clears all spring and motion history, so the jump is
        /// not measured as motion.
        /// </summary>
        public void ResetToHome()
        {
            _isDraggingPosition = false;
            _isTilting = false;
            _position = _homePosition;
            _positionTarget = _homePosition;
            _velocity = Vector3.zero;
            _tilt = Vector2.zero;
            _tiltTarget = Vector2.zero;
            _tiltVelocity = Vector2.zero;
            _restRotation = _homeRotation;
            _isActive = false;
            transform.SetPositionAndRotation(_homePosition, _homeRotation);

            if (_motionState != null)
            {
                _motionState.ResetMotion();
            }
        }

        /// <summary>Makes the current pose the home pose used by <see cref="ResetToHome"/> and the drag bounds.</summary>
        public void SetHomeToCurrentPose()
        {
            _homePosition = transform.position;
            _homeRotation = transform.rotation;
        }

        private void Reset()
        {
            // Sensible default when the component is first added in the editor.
            _pickLayers = LayerMask.GetMask(PickLayerName);
        }

        private void Awake()
        {
            // Optional: if present, it is told about R-teleports so they don't register as motion.
            _motionState = GetComponent<TankMotionState>();
        }

        private void OnEnable()
        {
            if (_camera == null)
            {
                // One-time lookup of the tagged main camera; a prefab cannot reference a scene camera.
                _camera = Camera.main;
            }

            if (_camera == null)
            {
                if (!_hasLoggedMissingCamera)
                {
                    Debug.LogError("TankDragController needs a Camera (none assigned and no MainCamera found).", this);
                    _hasLoggedMissingCamera = true;
                }

                enabled = false;
                return;
            }

            SetHomeToCurrentPose();
            SyncToTransform();
        }

        private void Update()
        {
            float deltaTime = Time.deltaTime;
            if (!(deltaTime > 0f) || _camera == null)
            {
                return;
            }

            if (!_isActive)
            {
                // Idle: someone else may have moved the tank. Adopt its pose so the next grab starts from there.
                SyncToTransform();
            }

            HandleInput(deltaTime);

            if (!_isActive)
            {
                return;
            }

            Integrate(deltaTime);

            Quaternion tiltRotation = Quaternion.AngleAxis(_tilt.x, _pitchAxis) * Quaternion.AngleAxis(_tilt.y, _rollAxis);
            transform.SetPositionAndRotation(_position, tiltRotation * _restRotation);

            if (!_isDraggingPosition && !_isTilting && IsSettled())
            {
                // Snap exactly onto the targets and hand the Transform back.
                Quaternion restingTilt = Quaternion.AngleAxis(_tiltTarget.x, _pitchAxis) *
                                         Quaternion.AngleAxis(_tiltTarget.y, _rollAxis);
                transform.SetPositionAndRotation(_positionTarget, restingTilt * _restRotation);
                _isActive = false;
            }
        }

        private void HandleInput(float deltaTime)
        {
            if (!DesktopInput.HasPointer)
            {
                return;
            }

            Vector2 pointer = DesktopInput.PointerPosition;

            if (DesktopInput.WasLetterPressedThisFrame('R'))
            {
                ResetToHome();
                return;
            }

            bool leftPressed = DesktopInput.WasPressedThisFrame(PointerButton.Left);
            bool rightPressed = DesktopInput.WasPressedThisFrame(PointerButton.Right);
            Vector3 grabPoint = default;
            if (leftPressed || rightPressed)
            {
                // Any click selects the tank under the pointer; a click that misses this tank deselects it.
                _isSelected = TryPick(pointer, out grabPoint);
            }

            if (leftPressed && _isSelected)
            {
                BeginActive();
                _isDraggingPosition = true;
                // The drag plane faces the camera and passes through the grabbed point, so the point under the
                // cursor stays under the cursor.
                _dragPlane = new Plane(-_camera.transform.forward, grabPoint);
                _grabOffset = _position - grabPoint;
            }

            if (rightPressed && _isSelected)
            {
                BeginActive();
                _isTilting = true;
                _lastPointer = pointer;
                SetTiltAxesFromCamera();
            }

            Vector2 arrows = DesktopInput.ArrowKeyAxes;
            if (_isSelected && !_isTilting && arrows != Vector2.zero)
            {
                if (!_isActive)
                {
                    // Only pick new axes from rest: changing them mid-swing would make the tank jump.
                    BeginActive();
                    SetTiltAxesFromCamera();
                }

                // (pitch, roll) = (up/down, right/left), as for a right-drag.
                float step = _keyTiltDegreesPerSecond * deltaTime;
                MoveTiltTarget(new Vector2(arrows.y * step, arrows.x * step));
            }

            if (_isDraggingPosition)
            {
                if (!DesktopInput.IsPressed(PointerButton.Left))
                {
                    // Dropped: the target stays where it is and the spring settles onto it.
                    _isDraggingPosition = false;
                }
                else
                {
                    Ray ray = _camera.ScreenPointToRay(pointer);
                    if (_dragPlane.Raycast(ray, out float enter))
                    {
                        _positionTarget = ClampToDragBounds(ray.GetPoint(enter) + _grabOffset);
                    }
                }
            }

            if (_isTilting)
            {
                if (!DesktopInput.IsPressed(PointerButton.Right))
                {
                    // Released: spring back to the pose the drag started from.
                    _isTilting = false;
                    _tiltTarget = Vector2.zero;
                }
                else
                {
                    Vector2 pointerDelta = pointer - _lastPointer;
                    _lastPointer = pointer;
                    // Mouse up pitches the top away from the camera; mouse right rolls the right side down.
                    MoveTiltTarget(new Vector2(pointerDelta.y, pointerDelta.x) * _tiltDegreesPerPixel);
                }
            }
        }

        /// <summary>
        /// Advances both springs with semi-implicit (symplectic) Euler in equal sub-steps no longer than
        /// <see cref="_maxSubstep"/>. Semi-implicit Euler (update v first, then x with the new v) keeps an
        /// undamped spring's energy bounded, and short sub-steps keep k = 150 s⁻² (ω₀ ≈ 12 rad/s) stable even at
        /// low frame rates.
        /// </summary>
        private void Integrate(float deltaTime)
        {
            int substeps = Mathf.Max(1, Mathf.CeilToInt(deltaTime / _maxSubstep));
            float h = deltaTime / substeps;

            // Critical damping is c = 2√k; scaling by ζ gives c = 2ζ√k (units 1/s).
            float damping = 2f * _dampingRatio * Mathf.Sqrt(_springStiffness);

            for (int i = 0; i < substeps; i++)
            {
                // a = k(target − x) − c·v, per axis.
                Vector3 acceleration = _springStiffness * (_positionTarget - _position) - damping * _velocity;
                _velocity += acceleration * h;
                _position += _velocity * h;

                Vector2 tiltAcceleration = _springStiffness * (_tiltTarget - _tilt) - damping * _tiltVelocity;
                _tiltVelocity += tiltAcceleration * h;
                _tilt += _tiltVelocity * h;
            }
        }

        /// <summary>Tilt about the camera's horizontal axes so the controls feel the same from any viewing angle.</summary>
        private void SetTiltAxesFromCamera()
        {
            _pitchAxis = HorizontalAxis(_camera.transform.right, Vector3.right);
            _rollAxis = HorizontalAxis(_camera.transform.forward, Vector3.forward);
        }

        /// <summary>
        /// Adds <paramref name="delta"/> (pitch, roll in degrees) to the tilt target, one axis at a time. A step is
        /// refused if it would take the tank's up axis past <see cref="_maxTiltDegrees"/> from vertical, unless it
        /// brings it back towards vertical; doing the axes separately lets the tilt slide along the limit.
        /// </summary>
        private void MoveTiltTarget(Vector2 delta)
        {
            float current = TiltFromVertical(_tiltTarget);
            Vector2 candidate = new Vector2(_tiltTarget.x + delta.x, _tiltTarget.y);
            float angle = TiltFromVertical(candidate);
            if (angle <= _maxTiltDegrees || angle <= current)
            {
                _tiltTarget = candidate;
                current = angle;
            }

            candidate = new Vector2(_tiltTarget.x, _tiltTarget.y + delta.y);
            angle = TiltFromVertical(candidate);
            if (angle <= _maxTiltDegrees || angle <= current)
            {
                _tiltTarget = candidate;
            }
        }

        /// <summary>Angle in degrees between vertical and the tank's up axis at a given (pitch, roll) tilt.</summary>
        private float TiltFromVertical(Vector2 tilt)
        {
            Quaternion rotation = Quaternion.AngleAxis(tilt.x, _pitchAxis) * Quaternion.AngleAxis(tilt.y, _rollAxis) *
                                  _restRotation;
            return Vector3.Angle(rotation * Vector3.up, Vector3.up);
        }

        private bool TryPick(Vector2 pointer, out Vector3 hitPoint)
        {
            Ray ray = _camera.ScreenPointToRay(pointer);
            // Pick proxies are triggers, so the query must include triggers explicitly.
            if (Physics.Raycast(ray, out RaycastHit hit, _maxPickDistance, _pickLayers, QueryTriggerInteraction.Collide)
                && hit.collider.transform.IsChildOf(transform))
            {
                hitPoint = hit.point;
                return true;
            }

            hitPoint = default;
            return false;
        }

        private void BeginActive()
        {
            if (!_isActive)
            {
                SyncToTransform();
                _isActive = true;
            }
        }

        /// <summary>Puts both springs at rest on the tank's current pose.</summary>
        private void SyncToTransform()
        {
            _position = transform.position;
            _positionTarget = _position;
            _velocity = Vector3.zero;
            _tilt = Vector2.zero;
            _tiltTarget = Vector2.zero;
            _tiltVelocity = Vector2.zero;
            _restRotation = transform.rotation;
        }

        private bool IsSettled()
        {
            return (_positionTarget - _position).sqrMagnitude < SettledDistance * SettledDistance &&
                   _velocity.sqrMagnitude < SettledSpeed * SettledSpeed &&
                   (_tiltTarget - _tilt).sqrMagnitude < SettledAngle * SettledAngle &&
                   _tiltVelocity.sqrMagnitude < SettledAngularSpeed * SettledAngularSpeed;
        }

        private Vector3 ClampToDragBounds(Vector3 worldPoint)
        {
            Vector3 min = _homePosition + _dragBounds.min;
            Vector3 max = _homePosition + _dragBounds.max;
            return new Vector3(
                Mathf.Clamp(worldPoint.x, min.x, max.x),
                Mathf.Clamp(worldPoint.y, min.y, max.y),
                Mathf.Clamp(worldPoint.z, min.z, max.z));
        }

        /// <summary>
        /// <paramref name="axis"/> projected onto the horizontal plane and normalized, or
        /// <paramref name="fallback"/> if it is (nearly) vertical.
        /// </summary>
        private static Vector3 HorizontalAxis(Vector3 axis, Vector3 fallback)
        {
            Vector3 horizontal = Vector3.ProjectOnPlane(axis, Vector3.up);
            return horizontal.sqrMagnitude > 1e-6f ? horizontal.normalized : fallback;
        }

        private void OnValidate()
        {
            // Must reach something on screen, and a finite ray keeps the physics query cheap.
            _maxPickDistance = Mathf.Clamp(_maxPickDistance, 0.1f, 10000f);
            // Below 1 s⁻² the tank barely follows; above 2000 s⁻² it is effectively rigid and needs tiny sub-steps.
            _springStiffness = Mathf.Clamp(_springStiffness, 1f, 2000f);
            // 0 = no damping (endless wobble); 2 = heavily overdamped. Negative would add energy.
            _dampingRatio = Mathf.Clamp(_dampingRatio, 0f, 2f);
            // Semi-implicit Euler is stable for h < 2/ω₀; 1/1000 s .. 1/30 s brackets every useful stiffness here.
            _maxSubstep = Mathf.Clamp(_maxSubstep, 0.001f, 1f / 30f);
            // Zero would disable tilting; 5°/px would flip the tank with a twitch.
            _tiltDegreesPerPixel = Mathf.Clamp(_tiltDegreesPerPixel, 0.01f, 5f);
            // Up to 150°: far enough to pour a bottle out (the fill solve handles any orientation, and liquid above an
            // opening pours out); turning a container fully upside down would make pitch and roll degenerate.
            _maxTiltDegrees = Mathf.Clamp(_maxTiltDegrees, 0f, 150f);
            // Zero would make the arrow keys do nothing; past 360°/s a tap would spin the tank out of control.
            _keyTiltDegreesPerSecond = Mathf.Clamp(_keyTiltDegreesPerSecond, 1f, 360f);
            // A negative size would invert the clamp region.
            _dragBounds.extents = Vector3.Max(_dragBounds.extents, Vector3.zero);
        }

        private void OnDrawGizmosSelected()
        {
            Vector3 home = Application.isPlaying ? _homePosition : transform.position;

            // Green: region the tank can be dragged within.
            Gizmos.color = new Color(0.4f, 1f, 0.4f, 1f);
            Gizmos.DrawWireCube(home + _dragBounds.center, _dragBounds.size);

            if (Application.isPlaying && _isActive)
            {
                // Magenta: where the position spring is pulling the tank.
                Gizmos.color = Color.magenta;
                Gizmos.DrawWireSphere(_positionTarget, 0.03f);
                Gizmos.DrawLine(transform.position, _positionTarget);
            }
        }
    }
}
