using EnhancedFishtanks.Input;
using EnhancedFishtanks.Liquid;
using UnityEngine;

namespace EnhancedFishtanks.Demo
{
    /// <summary>
    /// On-screen readout of one tank: acceleration magnitude, agitation and angular speed, plus (when a
    /// <see cref="LiquidSlosh"/> is assigned) the slosh natural frequencies and surface slopes, with a one-line
    /// reminder of the mouse and keyboard controls along the bottom of the screen. Press H to show or hide it.
    /// </summary>
    /// <remarks>
    /// A development and demo aid only. It reads an <see cref="ITankMotionSource"/> and draws with IMGUI. To keep
    /// the frame allocation-free it never formats numbers at runtime: every value from −99.99 to 99.99 is turned
    /// into a string once in <c>Awake</c>, and each frame simply picks the cached string for the rounded value.
    /// </remarks>
    public sealed class TankDebugHud : MonoBehaviour
    {
        // Two decimals, −99.99 .. 99.99: 19 999 cached strings (about 0.6 MB), built once.
        private const int MaxHundredths = 9999;
        private const int NumberTableSize = 2 * MaxHundredths + 1;
        private const float NumberResolution = 0.01f;
        private const string OverflowText = ">99.99";
        private const string UnderflowText = "<-99.99";

        private const string Title = "Tank motion   [H] hide";
        private const string AccelerationLabel = "|a|  (m/s²)";
        private const string AgitationLabel = "Agitation";
        private const string AngularSpeedLabel = "|ω|  (rad/s)";
        private const string FrequencyXLabel = "ω₀ x  (rad/s)";
        private const string FrequencyZLabel = "ω₀ z  (rad/s)";
        private const string SlopeXLabel = "slope s_x";
        private const string SlopeZLabel = "slope s_z";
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
                _numberStrings[i] = ((i - MaxHundredths) * NumberResolution).ToString("0.00");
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
            int rows = _slosh != null ? 8 : 4;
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
                DrawRow(x, y += rowHeight, labelWidth, rowWidth, rowHeight, FrequencyXLabel, _slosh.NaturalFrequencyX);
                DrawRow(x, y += rowHeight, labelWidth, rowWidth, rowHeight, FrequencyZLabel, _slosh.NaturalFrequencyZ);
                DrawRow(x, y += rowHeight, labelWidth, rowWidth, rowHeight, SlopeXLabel, _slosh.SlopeX);
                DrawRow(x, y += rowHeight, labelWidth, rowWidth, rowHeight, SlopeZLabel, _slosh.SlopeZ);
            }
        }

        private void DrawRow(float x, float y, float labelWidth, float rowWidth, float rowHeight, string label,
            float value)
        {
            GUI.Label(new Rect(x, y, labelWidth, rowHeight), label, _labelStyle);
            GUI.Label(new Rect(x + labelWidth, y, rowWidth - labelWidth, rowHeight), Format(value), _valueStyle);
        }

        /// <summary>Cached text for a value rounded to 0.01; no allocation.</summary>
        private string Format(float value)
        {
            if (float.IsNaN(value))
            {
                return _numberStrings[MaxHundredths];
            }

            if (value > MaxHundredths * NumberResolution)
            {
                return OverflowText;
            }

            if (value < -MaxHundredths * NumberResolution)
            {
                return UnderflowText;
            }

            return _numberStrings[Mathf.RoundToInt(value / NumberResolution) + MaxHundredths];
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
