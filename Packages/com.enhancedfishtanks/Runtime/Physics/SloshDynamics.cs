// How the sloshing modes move over time: SloshAxis steps the modes along one axis, SloshIntegrator steps a
// single mode (SloshModeState), SloshDamping gives each mode its damping and ViscousLean is the slow levelling
// of a liquid too thick to slosh. Physics.md §3–§5.

using System;
using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// The sloshing modes along one horizontal axis of a container: each mode's state and, for the current frame,
    /// its natural frequency, viscous damping ratio and forcing coefficient. Nothing is allocated after construction.
    /// </summary>
    public sealed class SloshAxis
    {
        private readonly SloshModeState[] _modes = new SloshModeState[SloshMath.ModesPerAxis];
        private readonly float[] _frequency = new float[SloshMath.ModesPerAxis];
        private readonly float[] _viscousDamping = new float[SloshMath.ModesPerAxis];
        private readonly float[] _forcing = new float[SloshMath.ModesPerAxis];

        /// <summary>Number of modes on the axis (<see cref="SloshMath.ModesPerAxis"/>).</summary>
        public int Count => _modes.Length;

        /// <summary>Amplitude β (m) of mode <paramref name="index"/>.</summary>
        public float Amplitude(int index)
        {
            return _modes[index].Amplitude;
        }

        /// <summary>This frame's natural angular frequency ω (rad/s) of mode <paramref name="index"/>.</summary>
        public float Frequency(int index)
        {
            return _frequency[index];
        }

        /// <summary>True when every mode's state is finite.</summary>
        public bool IsFinite
        {
            get
            {
                foreach (SloshModeState mode in _modes)
                {
                    if (!mode.IsFinite)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        /// <summary>Sets this frame's constants of mode <paramref name="index"/>.</summary>
        /// <param name="index">Mode index, 0 to <see cref="Count"/> − 1.</param>
        /// <param name="frequency">ω (rad/s).</param>
        /// <param name="viscousDamping">Physical viscous damping ratio ζ.</param>
        /// <param name="forcing">Forcing coefficient Q (dimensionless): β̈ responds to Q·a.</param>
        public void SetMode(int index, float frequency, float viscousDamping, float forcing)
        {
            _frequency[index] = frequency;
            _viscousDamping[index] = viscousDamping;
            _forcing[index] = forcing;
        }

        /// <summary>
        /// Advances every mode by <paramref name="deltaTime"/> under the horizontal acceleration
        /// <paramref name="acceleration"/>: β̈ + 2ζωβ̇ + ω²β = Q·a, with ζ the viscous damping plus
        /// <paramref name="residualDamping"/> plus the large-amplitude term from the wave height at the wall.
        /// </summary>
        /// <param name="acceleration">Driving acceleration along the axis (m/s²).</param>
        /// <param name="residualDamping">Damping ratio added to every mode.</param>
        /// <param name="amplitudeDamping">Coefficient c of <see cref="SloshDamping.LargeAmplitude"/>.</param>
        /// <param name="length">Surface length along the axis (m).</param>
        /// <param name="deltaTime">Time to advance (s).</param>
        public void Advance(float acceleration, float residualDamping, float amplitudeDamping, float length,
            float deltaTime)
        {
            // The wave height at the wall is bounded by the sum of the mode envelopes, which do not flicker through
            // zero each swing.
            float wallHeight = 0f;
            for (int i = 0; i < _modes.Length; i++)
            {
                wallHeight += SloshMath.ModeEnvelope(_modes[i], _frequency[i]);
            }

            float largeAmplitude = SloshDamping.LargeAmplitude(amplitudeDamping, wallHeight / Mathf.Max(length, 1e-4f));
            for (int i = 0; i < _modes.Length; i++)
            {
                float damping = Mathf.Clamp(_viscousDamping[i] + residualDamping + largeAmplitude, 0f,
                    SloshMath.MaximumDampingRatio);
                SloshIntegrator.Step(ref _modes[i], _frequency[i], damping, _forcing[i] * acceleration, deltaTime);
            }
        }

        /// <summary>Puts every mode at rest.</summary>
        public void Clear()
        {
            Array.Clear(_modes, 0, _modes.Length);
        }
    }

    /// <summary>State of one sloshing mode: its amplitude β (m) and the amplitude's rate of change (m/s).</summary>
    public struct SloshModeState
    {
        /// <summary>Mode amplitude β (m).</summary>
        public float Amplitude;

        /// <summary>Rate of change of the amplitude (m/s).</summary>
        public float Rate;

        /// <summary>True when both values are finite numbers.</summary>
        public bool IsFinite => float.IsFinite(Amplitude) && float.IsFinite(Rate);
    }

    /// <summary>
    /// Steps one mode, a damped driven oscillator β̈ = F − 2ζωβ̇ − ω²β, with semi-implicit Euler (damping taken
    /// implicitly, so any ζ is stable) in sub-steps short enough to be accurate and frame-rate independent.
    /// Details: Physics.md §5.
    /// </summary>
    public static class SloshIntegrator
    {
        /// <summary>Longest integration sub-step, in seconds.</summary>
        public const float MaximumSubstep = 1f / 240f;

        /// <summary>Equal sub-steps needed to advance <paramref name="deltaTime"/> in steps ≤ min(1/240 s, 0.1/ω).</summary>
        public static int SubstepCount(float deltaTime, float naturalFrequency)
        {
            float maxStep = Mathf.Min(MaximumSubstep, 0.1f / Mathf.Max(naturalFrequency, 1e-3f));
            return Mathf.Max(1, Mathf.CeilToInt(deltaTime / maxStep));
        }

        /// <summary>Advances one mode by <paramref name="deltaTime"/> with the forcing held constant.</summary>
        /// <param name="state">Mode state, updated in place.</param>
        /// <param name="naturalFrequency">ω (rad/s).</param>
        /// <param name="dampingRatio">ζ.</param>
        /// <param name="forcing">F, e.g. Qₘ·a (m/s²).</param>
        /// <param name="deltaTime">Time to advance (s); non-positive values do nothing.</param>
        public static void Step(ref SloshModeState state, float naturalFrequency, float dampingRatio, float forcing,
            float deltaTime)
        {
            if (!(deltaTime > 0f))
            {
                return;
            }

            int substeps = SubstepCount(deltaTime, naturalFrequency);
            float h = deltaTime / substeps;
            float omegaSquared = naturalFrequency * naturalFrequency;
            float damping = 2f * dampingRatio * naturalFrequency;

            float amplitude = state.Amplitude;
            float rate = state.Rate;
            for (int i = 0; i < substeps; i++)
            {
                // Damping on the new rate, solved for it: stable however thick the liquid.
                rate = (rate + (forcing - omegaSquared * amplitude) * h) / (1f + damping * h);
                amplitude += rate * h;
            }

            state.Amplitude = amplitude;
            state.Rate = rate;
        }
    }

    /// <summary>
    /// Damping ratios of the sloshing modes: the boundary layer on the walls (box or cylinder), viscosity in the
    /// bulk of the liquid, and the extra loss of large, breaking waves; and how slowly a very viscous liquid levels.
    /// Sources: Physics.md §3.
    /// </summary>
    public static class SloshDamping
    {
        /// <summary>
        /// Wall boundary-layer damping of mode n along one axis of a box (Keulegan 1959):
        /// ζ = √(ν/(2w²ω))·[w/b + 1 + 2πn(½ − h/w)/sinh(2πnh/w)].
        /// </summary>
        /// <param name="kinematicViscosity">ν (m²/s).</param>
        /// <param name="length">Length along the sloshing direction, w (m).</param>
        /// <param name="breadth">Breadth across it, b (m).</param>
        /// <param name="depth">Liquid depth, h (m).</param>
        /// <param name="naturalFrequency">ω of the mode (rad/s).</param>
        /// <param name="modeNumber">n (1 for the first mode).</param>
        public static float BoxWalls(float kinematicViscosity, float length, float breadth, float depth,
            float naturalFrequency, int modeNumber = 1)
        {
            float nu = Mathf.Max(kinematicViscosity, 0f);
            float w = Mathf.Max(length, 1e-4f);
            float b = Mathf.Max(breadth, 1e-4f);
            float h = Mathf.Max(depth, SloshMath.MinimumDepth);
            float omega = Mathf.Max(naturalFrequency, 1e-3f);
            float n = Mathf.Max(modeNumber, 1);
            float bottom = 2f * Mathf.PI * n * (0.5f - h / w) / SloshMath.Sinh(2f * Mathf.PI * n * h / w);
            return Mathf.Sqrt(nu / (2f * w * w * omega)) * (w / b + 1f + bottom);
        }

        /// <summary>
        /// Wall boundary-layer damping of the first mode of a flat-bottomed cylinder (Stephens et al. 1962):
        /// ζ = 0.83·√Re₁·tanh(1.84h/R)·[1 + 2(1 − h/R)/cosh(3.68h/R)], Re₁ = ν/(√g·R^1.5).
        /// </summary>
        public static float CylinderWalls(float kinematicViscosity, float radius, float depth)
        {
            float r = Mathf.Max(radius, 1e-4f);
            float depthRatio = Mathf.Max(depth, SloshMath.MinimumDepth) / r;
            float inverseReynolds = Mathf.Max(kinematicViscosity, 0f) /
                                    (Mathf.Sqrt(SloshMath.Gravity) * Mathf.Pow(r, 1.5f));
            return 0.83f * Mathf.Sqrt(inverseReynolds) * SloshMath.Tanh(1.84f * depthRatio) *
                   (1f + 2f * (1f - depthRatio) / SloshMath.Cosh(3.68f * depthRatio));
        }

        /// <summary>Damping from viscosity in the bulk of the liquid: ζ = 2νk²/ω (Lamb 1932, §348).</summary>
        public static float Bulk(float kinematicViscosity, float wavenumber, float naturalFrequency)
        {
            return 2f * Mathf.Max(kinematicViscosity, 0f) * wavenumber * wavenumber /
                   Mathf.Max(naturalFrequency, 1e-3f);
        }

        /// <summary>
        /// Time constant (s) over which a liquid too viscous to slosh flows level again after its container tilts:
        /// τ = 2νk/g in deep liquid (Lamb 1932, §349), or the longer τ = 3ν/(g·h³·k²) of a shallow layer (Orchard
        /// 1962). Water and oil level within microseconds, thick honey in a bottle in about a second.
        /// </summary>
        /// <param name="kinematicViscosity">ν (m²/s).</param>
        /// <param name="wavenumber">k of the first mode along the axis (rad/m).</param>
        /// <param name="depth">Liquid depth, h (m).</param>
        public static float LevellingTime(float kinematicViscosity, float wavenumber, float depth)
        {
            float nu = Mathf.Max(kinematicViscosity, 0f);
            float k = Mathf.Max(wavenumber, 1e-4f);
            float h = Mathf.Max(depth, SloshMath.MinimumDepth);
            float deep = 2f * nu * k / SloshMath.Gravity;
            float shallow = 3f * nu / (SloshMath.Gravity * h * h * h * k * k);
            return Mathf.Max(deep, shallow);
        }

        /// <summary>
        /// Extra damping of large, steep or breaking waves: ζ = c · (wave height at the wall / tank length).
        /// c is a tuning parameter.
        /// </summary>
        public static float LargeAmplitude(float coefficient, float relativeWallHeight)
        {
            return Mathf.Max(coefficient, 0f) * Mathf.Abs(relativeWallHeight);
        }
    }

    /// <summary>
    /// Viscous levelling of a liquid too thick to slosh: after a tilt its surface first turns with the container, then
    /// its tilt angle relaxes to level over <see cref="SloshDamping.LevellingTime"/>. Slopes are tan of the tilt along
    /// one horizontal axis, with the surface normal n ∝ up − s_x·x̂ − s_z·ẑ. Sources: Physics.md §3.
    /// </summary>
    public static class ViscousLean
    {
        /// <summary>Steepest lean held, in degrees: beyond it the surface would stand on end.</summary>
        public const float MaximumAngleDegrees = 85f;

        /// <summary>
        /// Slope s = −(n·axis)/n_y of a surface normal <paramref name="normal"/> along a horizontal unit
        /// <paramref name="axis"/>. A normal tipped past horizontal gives a steep slope that <see cref="Relax"/> holds
        /// at <see cref="MaximumAngleDegrees"/>.
        /// </summary>
        public static float Slope(Vector3 normal, Vector3 axis)
        {
            return -Vector3.Dot(normal, axis) / Mathf.Max(normal.y, 1e-3f);
        }

        /// <summary>
        /// One step of a lean slope relaxing to level: its angle decays as e^(−Δt/τ) (decaying the slope instead
        /// would barely move a steep surface) and is held at <see cref="MaximumAngleDegrees"/>. A non-positive step
        /// only applies the hold.
        /// </summary>
        /// <param name="slope">The lean slope s along one axis.</param>
        /// <param name="deltaTime">Step length Δt (s).</param>
        /// <param name="levellingTime">τ (s), from <see cref="SloshDamping.LevellingTime"/>.</param>
        public static float Relax(float slope, float deltaTime, float levellingTime)
        {
            float angle = Mathf.Min(Mathf.Atan(Mathf.Abs(slope)), MaximumAngleDegrees * Mathf.Deg2Rad);
            if (deltaTime > 0f)
            {
                angle *= Mathf.Exp(-deltaTime / Mathf.Max(levellingTime, 1e-6f));
            }

            return Mathf.Sign(slope) * Mathf.Tan(angle);
        }

        /// <summary>
        /// First-mode amplitude (m) whose mean slope is <paramref name="slope"/>, for a mode with mean-slope factor
        /// <paramref name="meanSlopeFactor"/> (slope per metre of amplitude); 0 for a mode with no mean slope.
        /// </summary>
        public static float Amplitude(float slope, float meanSlopeFactor)
        {
            return Mathf.Abs(meanSlopeFactor) > 1e-6f ? slope / meanSlopeFactor : 0f;
        }
    }
}
