using EnhancedFishtanks.Liquid;
using EnhancedFishtanks.Tank;
using UnityEngine;

namespace EnhancedFishtanks.Demo
{
    /// <summary>
    /// On-screen readout of one tank: acceleration magnitude, agitation and angular speed, plus (when a
    /// <see cref="LiquidSlosh"/> is assigned) the tilt of the liquid's mean surface, with a one-line
    /// reminder of the mouse and keyboard controls along the bottom of the screen. Press H to show or hide it.
    /// </summary>
    /// <remarks>
    /// A development and demo aid only. It reads an <see cref="ITankMotionSource"/> and draws with IMGUI.
    /// </remarks>
    [AddComponentMenu("Enhanced Fishtanks/Demo/Tank Debug Hud")]
    public sealed class TankDebugHud : MonoBehaviour
    {
        private const string Title = "Tank motion   [H] hide";
        private const string AccelerationLabel = "|a|  (m/s²)";
        private const string AgitationLabel = "Agitation";
        private const string AngularSpeedLabel = "|ω|  (rad/s)";
        private const string TiltLabel = "Surface tilt (°)";
        private const string ControlsHint =
            "Left-drag: move   Right-drag: tilt   Click + arrow keys: tilt and hold   R: reset";

        [Tooltip("The tank to read: any component implementing ITankMotionSource (e.g. TankMotionState).")]
        [SerializeField]
        private MonoBehaviour _motionSource;

        [Tooltip("Optional: the tank's liquid, to also show slosh frequencies and slopes.")]
        [SerializeField]
        private LiquidSlosh _slosh;

        [Tooltip("Show the HUD when play starts.")]
        [SerializeField]
        private bool _visible = true;

        [Tooltip("Top-left corner of the panel, in screen pixels.")]
        [SerializeField]
        private Vector2 _screenPosition = new Vector2(12f, 12f);

        private ITankMotionSource _motion;
        private GUIStyle _labelStyle;
        private GUIStyle _valueStyle;

        /// <summary>Whether the panel is currently drawn.</summary>
        public bool Visible
        {
            get => _visible;
            set => _visible = value;
        }

        private void Awake()
        {
            _motion = _motionSource as ITankMotionSource;
            if (_motion == null)
            {
                Debug.LogError("TankDebugHud needs a Motion Source that implements ITankMotionSource.", this);
                enabled = false;
            }
        }

        private void Update()
        {
            if (DesktopInput.WasLetterPressedThisFrame('H'))
            {
                _visible = !_visible;
            }
        }

        private void OnGUI()
        {
            if (!_visible || _motion == null)
            {
                return;
            }

            if (_labelStyle == null)
            {
                // GUI.skin may only be touched inside OnGUI; create the styles once, on first use.
                _labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 14 };
                _labelStyle.normal.textColor = Color.white;
                _valueStyle = new GUIStyle(_labelStyle) { alignment = TextAnchor.UpperRight };
            }

            const float width = 230f;
            const float rowHeight = 20f;
            const float labelWidth = 120f;
            float rowWidth = width - 16f;
            int rows = _slosh != null ? 5 : 4;
            float x = _screenPosition.x;
            float y = _screenPosition.y;

            // Controls reminder, bottom-left.
            GUI.Label(new Rect(8f, Screen.height - rowHeight - 8f, Screen.width - 16f, rowHeight), ControlsHint,
                _labelStyle);

            GUI.Box(new Rect(x, y, width, rows * rowHeight + 12f), GUIContent.none);
            x += 8f;
            y += 4f;
            GUI.Label(new Rect(x, y, rowWidth, rowHeight), Title, _labelStyle);

            DrawRow(x, y += rowHeight, labelWidth, rowWidth, rowHeight, AccelerationLabel,
                _motion.LinearAcceleration.magnitude);
            DrawRow(x, y += rowHeight, labelWidth, rowWidth, rowHeight, AgitationLabel, _motion.Agitation);
            DrawRow(x, y += rowHeight, labelWidth, rowWidth, rowHeight, AngularSpeedLabel,
                _motion.AngularVelocity.magnitude);

            if (_slosh != null)
            {
                DrawRow(x, y += rowHeight, labelWidth, rowWidth, rowHeight, TiltLabel,
                    Vector3.Angle(Vector3.up, _slosh.SurfaceNormal));
            }
        }

        private void DrawRow(float x, float y, float labelWidth, float rowWidth, float rowHeight, string label,
            float value)
        {
            GUI.Label(new Rect(x, y, labelWidth, rowHeight), label, _labelStyle);
            GUI.Label(new Rect(x + labelWidth, y, rowWidth - labelWidth, rowHeight), Format(value), _valueStyle);
        }

        /// <summary>The value to two decimals (0.00 for NaN).</summary>
        private static string Format(float value)
        {
            return float.IsNaN(value) ? "0.00" : value.ToString("0.00");
        }

        private void OnValidate()
        {
            // Rule: an Inspector-assigned interface must be checked. Clear a reference that doesn't implement it.
            if (_motionSource != null && !(_motionSource is ITankMotionSource))
            {
                Debug.LogWarning($"{_motionSource.GetType().Name} does not implement ITankMotionSource.", this);
                _motionSource = null;
            }

            // Keep the panel on screen.
            _screenPosition = Vector2.Max(_screenPosition, Vector2.zero);
        }
    }
}
