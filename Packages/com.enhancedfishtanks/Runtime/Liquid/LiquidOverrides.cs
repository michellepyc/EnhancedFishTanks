using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// This container's own liquid colour and viscosity, on top of its <see cref="LiquidPreset"/>. Several containers
    /// can share one preset asset and still differ, and the values can be changed live in the Inspector while playing.
    /// </summary>
    /// <remarks>
    /// While enabled in Play mode it gives the container's <see cref="LiquidSlosh"/> a private copy of the preset
    /// with these values; disabling it hands the shared preset back. The asset itself is never changed. Absorption,
    /// foam and ripples stay the preset's.
    /// </remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(LiquidSlosh))]
    [AddComponentMenu("Enhanced Fishtanks/Liquid Overrides")]
    public sealed class LiquidOverrides : MonoBehaviour
    {
        [Tooltip("Colour of the liquid body; alpha is how opaque a deep view through it gets.")]
        [SerializeField]
        private Color _waterColor = new Color(0.08f, 0.42f, 0.48f, 0.95f);

        [Tooltip("Tint of the free surface seen from above; alpha is how strongly it shows.")]
        [SerializeField]
        private Color _surfaceColor = new Color(0.7f, 0.9f, 0.95f, 0.5f);

        [Tooltip("Kinematic viscosity ν in m²/s: water ≈ 1e-6, oil ≈ 9e-5, thick honey ≈ 0.15. Thicker liquid " +
                 "sloshes less; very thick liquid lags behind a tilt and creeps level.")]
        [SerializeField]
        private float _kinematicViscosity = SloshMath.WaterKinematicViscosity;

        private LiquidSlosh _slosh;
        private LiquidPreset _shared;
        private LiquidPreset _copy;

        /// <summary>Colour of the liquid body (alpha: opacity of a deep view).</summary>
        public Color WaterColor
        {
            get => _waterColor;
            set
            {
                _waterColor = value;
                Apply();
            }
        }

        /// <summary>Tint of the free surface (alpha: strength).</summary>
        public Color SurfaceColor
        {
            get => _surfaceColor;
            set
            {
                _surfaceColor = value;
                Apply();
            }
        }

        /// <summary>Kinematic viscosity ν (m²/s).</summary>
        public float KinematicViscosity
        {
            get => _kinematicViscosity;
            set
            {
                _kinematicViscosity = value;
                Apply();
            }
        }

        private void Reset()
        {
            // Start from the preset already on the container, so adding the component changes nothing.
            LiquidPreset preset = GetComponent<LiquidSlosh>().Preset;
            if (preset != null)
            {
                _waterColor = preset.WaterColor;
                _surfaceColor = preset.SurfaceColor;
                _kinematicViscosity = preset.KinematicViscosity;
            }
        }

        private void OnEnable()
        {
            _slosh = GetComponent<LiquidSlosh>();
            _shared = _slosh.Preset;
            _copy = _shared != null ? Instantiate(_shared) : ScriptableObject.CreateInstance<LiquidPreset>();
            _copy.name = (_shared != null ? _shared.name : "Liquid") + " (" + name + ")";
            _copy.hideFlags = HideFlags.DontSave;
            _slosh.Preset = _copy;
            Apply();
        }

        private void OnDisable()
        {
            if (_slosh != null && _slosh.Preset == _copy)
            {
                _slosh.Preset = _shared;
            }

            Destroy(_copy);
            _copy = null;
        }

        private void OnValidate()
        {
            // Same limits as LiquidPreset: positive viscosity up to far beyond any pourable liquid.
            _kinematicViscosity = Mathf.Clamp(_kinematicViscosity, 1e-8f, 1f);
            // Inspector edits while playing go straight to the copy.
            Apply();
        }

        private void Apply()
        {
            if (_copy != null)
            {
                _copy.SetColorsAndViscosity(_waterColor, _surfaceColor, _kinematicViscosity);
            }
        }
    }
}
