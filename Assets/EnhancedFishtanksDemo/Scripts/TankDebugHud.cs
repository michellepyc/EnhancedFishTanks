using EnhancedFishtanks.Input;
using UnityEngine;

namespace EnhancedFishtanks.Demo
{
    /// <summary>
    /// On-screen readout of one tank's motion: acceleration magnitude, agitation and angular speed. Press H to
    /// show or hide it.
    /// </summary>
    /// <remarks>
    /// A development and demo aid only. It reads an <see cref="ITankMotionSource"/> and draws with IMGUI. To keep
    /// the frame allocation-free it never formats numbers at runtime: every value from 0.00 to 99.99 is turned
    /// into a string once in <c>Awake</c>, and each frame simply picks the cached string for the rounded value.
    /// </remarks>
    public sealed class TankDebugHud : MonoBehaviour
    {
        // Two decimals, 0.00 .. 99.99: 10 000 cached strings (about 0.3 MB), built once.
        private const int NumberTableSize = 10000;
        private const float NumberResolution = 0.01f;
        private const string OverflowText = ">99.99";

        private const string Title = "Tank motion   [H] hide";
        private const string AccelerationLabel = "|a|  (m/s²)";
        private const string AgitationLabel = "Agitation";
        private const string AngularSpeedLabel = "|ω|  (rad/s)";

        [Tooltip("The tank to read: any component implementing ITankMotionSource (e.g. TankMotionState).")]
        [SerializeField]
        private MonoBehaviour _motionSource;

        [Tooltip("Show the HUD when play starts.")]
        [SerializeField]
        private bool _visible = true;

        [Tooltip("Top-left corner of the panel, in screen pixels.")]
        [SerializeField]
        private Vector2 _screenPosition = new Vector2(12f, 12f);

        private ITankMotionSource _motion;
        private string[] _numberStrings;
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
                return;
            }

            _numberStrings = new string[NumberTableSize];
            for (int i = 0; i < NumberTableSize; i++)
            {
                _numberStrings[i] = (i * NumberResolution).ToString("0.00");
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
            float x = _screenPosition.x;
            float y = _screenPosition.y;

            GUI.Box(new Rect(x, y, width, 4f * rowHeight + 12f), GUIContent.none);
            x += 8f;
            y += 4f;
            GUI.Label(new Rect(x, y, width - 16f, rowHeight), Title, _labelStyle);

            DrawRow(x, y += rowHeight, labelWidth, width - 16f, rowHeight, AccelerationLabel,
                _motion.LinearAcceleration.magnitude);
            DrawRow(x, y += rowHeight, labelWidth, width - 16f, rowHeight, AgitationLabel, _motion.Agitation);
            DrawRow(x, y += rowHeight, labelWidth, width - 16f, rowHeight, AngularSpeedLabel,
                _motion.AngularVelocity.magnitude);
        }

        private void DrawRow(float x, float y, float labelWidth, float rowWidth, float rowHeight, string label,
            float value)
        {
            GUI.Label(new Rect(x, y, labelWidth, rowHeight), label, _labelStyle);
            GUI.Label(new Rect(x + labelWidth, y, rowWidth - labelWidth, rowHeight), Format(value), _valueStyle);
        }

        /// <summary>Cached text for a non-negative value, rounded to 0.01; no allocation.</summary>
        private string Format(float value)
        {
            if (!(value >= 0f))
            {
                // Negative or NaN: magnitudes shown here are never negative, so this only guards bad input.
                return _numberStrings[0];
            }

            int index = Mathf.RoundToInt(value / NumberResolution);
            return index < NumberTableSize ? _numberStrings[index] : OverflowText;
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
