using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// A reusable description of one liquid: how it moves (viscosity) and how it looks (colour and absorption).
    /// </summary>
    /// <remarks>
    /// Assign a preset to a tank's <see cref="LiquidSlosh"/>: the slosh model takes its damping from the viscosity,
    /// and <see cref="LiquidRenderer"/> copies the colours and absorption into the tank's own material instances.
    /// The same container can therefore hold water, oil or honey just by swapping the asset, and many tanks can
    /// share one preset without sharing any runtime state.
    /// <para>
    /// Typical kinematic viscosities near room temperature (APPROXIMATE; they vary strongly with temperature and
    /// product): water 1.0e-6, vegetable oil about 9e-5, honey about 2e-3 m²/s.
    /// </para>
    /// </remarks>
    [CreateAssetMenu(fileName = "LiquidPreset", menuName = "Enhanced Fishtanks/Liquid Preset")]
    public sealed class LiquidPreset : ScriptableObject
    {
        [Tooltip("Kinematic viscosity ν in m²/s (water ≈ 1e-6). Sets how quickly sloshing dies out.")]
        [SerializeField]
        private float _kinematicViscosity = 1.0e-6f;

        [Tooltip("Body colour (rgb) and maximum opacity (a).")]
        [SerializeField]
        private Color _waterColor = new Color(0.08f, 0.42f, 0.48f, 0.95f);

        [Tooltip("Tint of the free surface (rgb) and its strength (a).")]
        [SerializeField]
        private Color _surfaceColor = new Color(0.7f, 0.9f, 0.95f, 0.5f);

        [Tooltip("Absorption coefficient σ in 1/m: opacity through a path of length d is 1 − exp(−σ d).")]
        [SerializeField]
        private float _absorption = 1.5f;

        [Tooltip("Strength of the cosmetic surface ripples (0 = mirror-flat). Agitation and viscosity scale it further.")]
        [SerializeField]
        [Range(0f, 1f)]
        private float _rippleStrength = 1f;

        /// <summary>Kinematic viscosity ν (m²/s).</summary>
        public float KinematicViscosity => _kinematicViscosity;

        /// <summary>Body colour (rgb) and maximum opacity (a).</summary>
        public Color WaterColor => _waterColor;

        /// <summary>Surface tint (rgb) and strength (a).</summary>
        public Color SurfaceColor => _surfaceColor;

        /// <summary>Absorption coefficient σ (1/m).</summary>
        public float Absorption => _absorption;

        /// <summary>Strength of the cosmetic surface ripples (0–1); see <see cref="LiquidEffectsMath"/>.</summary>
        public float RippleStrength => _rippleStrength;

        /// <summary>
        /// Increases every time the preset is edited in the Inspector, so renderers using it can re-apply the new
        /// values while the game runs.
        /// </summary>
        public int Revision { get; private set; }

        private void OnValidate()
        {
            // Must be positive (zero viscosity would mean no damping at all); 1 m²/s is far beyond any pourable
            // liquid, and the damping clamp saturates long before it.
            _kinematicViscosity = Mathf.Clamp(_kinematicViscosity, 1e-8f, 1f);
            // Colours are blended with straight alpha; keep every channel in [0, 1].
            _waterColor = Clamp01(_waterColor);
            _surfaceColor = Clamp01(_surfaceColor);
            // Negative absorption would make the liquid emit light; 50/m is already opaque within 10 cm.
            _absorption = Mathf.Clamp(_absorption, 0f, 50f);
            // A fraction of full ripple strength.
            _rippleStrength = Mathf.Clamp01(_rippleStrength);
            Revision++;
        }

        private static Color Clamp01(Color c)
        {
            return new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), Mathf.Clamp01(c.a));
        }
    }
}
