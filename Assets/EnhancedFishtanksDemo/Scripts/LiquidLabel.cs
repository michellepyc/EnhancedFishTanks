using EnhancedFishtanks.Liquid;
using UnityEngine;

namespace EnhancedFishtanks.Demo
{
    /// <summary>
    /// Writes a container's liquid name and current viscosity onto a 3D text label, e.g. "Honey" over
    /// "ν 0.15 m²/s". It follows the liquid while playing, so a viscosity changed in the Inspector shows at once.
    /// </summary>
    [RequireComponent(typeof(TextMesh))]
    [AddComponentMenu("Enhanced Fishtanks/Demo/Liquid Label")]
    public sealed class LiquidLabel : MonoBehaviour
    {
        [Tooltip("The container whose liquid is described.")]
        [SerializeField]
        private LiquidSlosh _liquid;

        [Tooltip("First line of the label, e.g. Honey.")]
        [SerializeField]
        private string _title = "Water";

        private TextMesh _text;
        private float _shownViscosity = -1f;

        private void Awake()
        {
            _text = GetComponent<TextMesh>();
        }

        private void Update()
        {
            if (_liquid == null)
            {
                return;
            }

            // Rebuilt only when the value changes, so there is no string garbage per frame.
            float viscosity = _liquid.KinematicViscosity;
            if (viscosity == _shownViscosity)
            {
                return;
            }

            _shownViscosity = viscosity;
            _text.text = Format(_title, viscosity);
        }

        /// <summary>The label text: the title, then the viscosity in m²/s (scientific notation below 0.01).</summary>
        public static string Format(string title, float viscosity)
        {
            string value = viscosity >= 0.01f ? viscosity.ToString("0.###") : viscosity.ToString("0.0e0");
            return title + "\nν " + value + " m²/s";
        }
    }
}
