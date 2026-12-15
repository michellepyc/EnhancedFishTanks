using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// A reusable description of one liquid: how it moves (viscosity) and how it looks (colour and absorption).
    /// </summary>
    /// <remarks>
    /// Assign it to a tank's <see cref="LiquidSlosh"/>; swapping the asset turns water into oil or honey. Typical
    /// kinematic viscosities (APPROXIMATE): water 1.0e-6, vegetable oil about 9e-5, runny honey about 2e-3, thick
    /// (cold or set) honey about 0.15 m²/s. Above about 0.01 a liquid no longer sloshes but lags behind a tilt.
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

        [Tooltip("Per-channel multipliers of σ (red, green, blue). Channels absorbed less show through thin layers " +
                 "(cola: red edges). (1, 1, 1) absorbs all colours alike.")]
        [SerializeField]
        private Vector3 _absorptionPerChannel = Vector3.one;

        [Tooltip("How much thick paths darken towards their transmitted brightness (0 = not at all; cola ≈ 0.8).")]
        [SerializeField]
        [Range(0f, 1f)]
        private float _thicknessDarkening;

        [Tooltip("Strength of the cosmetic surface ripples (0 = mirror-flat). Agitation and viscosity scale it further.")]
        [SerializeField]
        [Range(0f, 1f)]
        private float _rippleStrength = 1f;

        [Tooltip("Foam colour (rgb) and opacity (a).")]
        [SerializeField]
        private Color _foamColor = new Color(0.95f, 0.98f, 1f, 0.85f);

        [Tooltip("Foam the liquid keeps at rest (0–1): a soda's head; a little gives water a visible meniscus line.")]
        [SerializeField]
        [Range(0f, 1f)]
        private float _restFoam = 0.04f;

        [Tooltip("How long foam takes to die down after shaking or a splash (s): the release time constant.")]
        [SerializeField]
        private float _foamLifetime = 1.2f;

        [Tooltip("Thickness (m) of the foam head seen through the glass at full foam (soda ≈ 0.01).")]
        [SerializeField]
        private float _foamHeadThickness = 0.002f;

        /// <summary>Kinematic viscosity ν (m²/s).</summary>
        public float KinematicViscosity => _kinematicViscosity;

        /// <summary>Body colour (rgb) and maximum opacity (a).</summary>
        public Color WaterColor => _waterColor;

        /// <summary>Surface tint (rgb) and strength (a).</summary>
        public Color SurfaceColor => _surfaceColor;

        /// <summary>Absorption coefficient σ (1/m).</summary>
        public float Absorption => _absorption;

        /// <summary>Per-channel multipliers of σ (red, green, blue).</summary>
        public Vector3 AbsorptionPerChannel => _absorptionPerChannel;

        /// <summary>How much thick paths darken (0–1).</summary>
        public float ThicknessDarkening => _thicknessDarkening;

        /// <summary>Strength of the cosmetic surface ripples (0–1); see <see cref="LiquidEffectsMath"/>.</summary>
        public float RippleStrength => _rippleStrength;

        /// <summary>Foam colour (rgb) and opacity (a).</summary>
        public Color FoamColor => _foamColor;

        /// <summary>Foam kept at rest (0–1).</summary>
        public float RestFoam => _restFoam;

        /// <summary>Release time constant of the foam amount (s).</summary>
        public float FoamLifetime => _foamLifetime;

        /// <summary>Foam head thickness at full foam (m).</summary>
        public float FoamHeadThickness => _foamHeadThickness;

        /// <summary>
        /// Increases every time the preset is edited in the Inspector, so renderers using it can re-apply the new
        /// values while the game runs.
        /// </summary>
        public int Revision { get; private set; }

        /// <summary>
        /// Sets the colours and viscosity while the game runs, clamped as in the Inspector. Meant for a per-container
        /// copy (see <see cref="LiquidOverrides"/>), not a shared asset; renderers pick the change up through
        /// <see cref="Revision"/>.
        /// </summary>
        public void SetColorsAndViscosity(Color waterColor, Color surfaceColor, float kinematicViscosity)
        {
            _waterColor = waterColor;
            _surfaceColor = surfaceColor;
            _kinematicViscosity = kinematicViscosity;
            OnValidate();
        }

        private void OnValidate()
        {
            // Must be positive (zero viscosity would mean no damping at all); 1 m²/s is far beyond any pourable
            // liquid, and the damping clamp saturates long before it.
            _kinematicViscosity = Mathf.Clamp(_kinematicViscosity, 1e-8f, 1f);
            // Colours are blended with straight alpha; keep every channel in [0, 1].
            _waterColor = Clamp01(_waterColor);
            _surfaceColor = Clamp01(_surfaceColor);
            // Negative absorption would make the liquid emit light. Blending is linear, so a few percent of
            // transmitted light still reads as clearly see-through on screen: a dark drink like cola needs
            // σ ≈ 90/m to look nearly black through 8 cm. 200/m is black within 3 cm.
            _absorption = Mathf.Clamp(_absorption, 0f, 200f);
            // Each channel's multiplier: zero would make that colour pass unabsorbed forever; 5 is plenty of spread.
            _absorptionPerChannel = new Vector3(Mathf.Clamp(_absorptionPerChannel.x, 0.05f, 5f),
                Mathf.Clamp(_absorptionPerChannel.y, 0.05f, 5f), Mathf.Clamp(_absorptionPerChannel.z, 0.05f, 5f));
            _thicknessDarkening = Mathf.Clamp01(_thicknessDarkening);
            // A fraction of full ripple strength.
            _rippleStrength = Mathf.Clamp01(_rippleStrength);
            _foamColor = Clamp01(_foamColor);
            // Fractions of full foam.
            _restFoam = Mathf.Clamp01(_restFoam);
            // Below 0.05 s foam would flicker off between frames; a minute is longer than any shot.
            _foamLifetime = Mathf.Clamp(_foamLifetime, 0.05f, 60f);
            // A head of more than 5 cm would swallow a whole cup.
            _foamHeadThickness = Mathf.Clamp(_foamHeadThickness, 0f, 0.05f);
            Revision++;
        }

        private static Color Clamp01(Color c)
        {
            return new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), Mathf.Clamp01(c.a));
        }
    }
}
