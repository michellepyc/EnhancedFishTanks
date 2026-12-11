# Enhanced Fishtanks: the physics behind the code

The code keeps one-line summaries and formulas; this file has the reasoning, the sources and the approximations.
Section numbers are referenced from the code as `Documentation~/Physics.md §N`.

## 1. Sloshing modes of a box (`BoxModes`, `SloshMath`)

Linear potential-flow theory (Faltinsen & Timokha 2009; Dodge 2000) writes the free surface of liquid in a
rectangular tank of length L as a sum of standing-wave modes

    η(x, t) = Σ βₘ(t)·ψₘ(x),   ψₘ(x) = cos(mπ(x + L/2)/L),   kₘ = mπ/L,   ωₘ² = g·kₘ·tanh(kₘh).

When the tank accelerates horizontally with a(t), each mode is a damped, driven oscillator:

    β̈ₘ + 2ζₘωₘβ̇ₘ + ωₘ²βₘ = Qₘ·a,   Qₘ = kₘ·tanh(kₘh)·xₘ,

where −xₘ is the projection of x onto ψₘ: xₘ = 4L/(m²π²) for odd m and 0 for even m. So only the odd,
antisymmetric modes respond to horizontal shaking. Under constant acceleration all modes together settle on the
quasi-static tilted plane η = −(a/g)·x, because the projections sum to x.

- **Four modes per axis** (m = 1, 3, 5, 7) capture 99.99 % of that tilt (Σ 1/m⁴ over them is 0.9999 of the infinite
  sum) and fit in one `float4` shader property.
- **Mean slope.** The least-squares plane through the modal surface has slope ∫x·ψₘ dx / ∫x² dx = −24/(m²π²L) per
  unit amplitude of odd mode m. It tilts the published `SurfacePlane`.
- **Symmetric modes** (m = 2, 4) integrate to zero over the tank, like all the modes, so the volume never changes.
  Only vertical shaking drives them (§4).
- **Mode sizes follow the actual surface.** `LiquidSlosh` uses the length of the free surface along each slosh axis
  (the chord of a tilted box), not the tank's nominal size.

## 2. Sloshing modes of a cylinder (`CylinderModes`)

The antisymmetric modes of an upright circular cylinder of radius R are J₁(ξₙr/R)·cosθ (Dodge 2000), with ξₙ the
zeros of J₁′ (1.8412, 5.3314, 8.5363, 11.7060; Abramowitz & Stegun table 9.5), kₙ = ξₙ/R and the same dispersion
relation as the box. Along the other horizontal axis the shape uses sinθ (the coordinates swapped). Shapes are
normalised by J₁(ξₙ) so they are ±1 at the wall; higher modes have inner crests taller than that, bounded by
max|J₁| = 0.58187.

- **Forcing.** The projection of x onto ψₙ is xₙ = 2R/(ξₙ² − 1), from ∫r²J₁(kr)dr = r²J₂(kr)/k and J₂(ξₙ) = J₁(ξₙ)/ξₙ
  at the roots of J₁′. So Qₙ = −2ξₙ·tanh(kₙh)/(ξₙ² − 1), dimensionless.
- **Mean slope.** ∬x·ψₙ dA / ∬x² dA = (πR³/ξₙ²)/(πR⁴/4) = 4/(ξₙ²R).
- **Axisymmetric ("breathing") modes** J₀(λₙr/R), λₙ the zeros of J₁ (3.8317, 7.0156). They meet the wall with zero
  slope because J₀′ = −J₁ vanishes there, and add no volume because ∫J₀(λr)r dr = R·J₁(λR)/λ = 0.
- **Lathed containers** (cups, bottles) use the cylinder modes with the radius of the free surface at its current
  height. A tilted lathe's level ellipse is mapped onto a circle of that radius.
- **Bessel functions** use the rational and asymptotic approximations of Press et al., *Numerical Recipes*
  (`bessj0`, `bessj1`), absolute error about 1e-8, identical in C# and HLSL.

## 3. Damping (`SloshDamping`)

- **Box walls** (Keulegan 1959, as given by Faltinsen & Timokha 2009): the laminar boundary layer on the wetted walls
  and bottom gives ζₙ = √(ν/(2w²ωₙ))·[w/b + 1 + 2πn(½ − h/w)/sinh(2πnh/w)], with w the length along the slosh, b the
  breadth across it and h the depth. The w/b term is the two side walls, the 1 the end walls, the last term the
  bottom. This is a lower bound: experiments measure about 1.5× more (Bäuerlein & Avila 2021, 0.5 m water tank:
  8.4·10⁻³ measured against 5.57·10⁻³ predicted), because it omits bulk, surface-tension and free-surface effects.
- **Cylinder walls** (Stephens et al. 1962; Dodge 2000 eq. 2.7a): ζ = 0.83·√Re₁·tanh(1.84h/R)·[1 + 2(1 − h/R)/
  cosh(3.68h/R)], Re₁ = ν/(√g·R^1.5), an inverse Reynolds number on the velocity scale √(gR). Valid while the wave at
  the wall stays below about 0.1R. Higher cylinder modes reuse it (an approximation).
- **Bulk** (Lamb 1932, §348): a wave of wavenumber k loses amplitude at 2νk² to internal viscous stresses, so
  ζ = 2νk²/ω. Negligible for water in big tanks; it matters for honey in a cup and for short waves.
- **Large amplitude**: damping rises once waves get steep, run up the walls and break (Dodge 2000: noticeably
  nonlinear above a wall amplitude of about 10 % of the tank size; Bäuerlein & Avila 2021). Modelled as
  ζ = c·η_wall/L, the amplitude-dependent damping used in equivalent mechanical models. c is a tuning parameter.
- The total is capped at `SloshMath.MaximumDampingRatio` = 2; more makes no visible difference.

## 4. Vertical motion and rotation (`SloshForcing`)

- **Effective gravity.** In the tank's frame the liquid feels g + a_up. Lifting stiffens the slosh, dropping softens
  it. Since every ω² is proportional to g_eff, shaking up and down modulates the restoring force: each mode obeys a
  damped Mathieu equation and grows when the shaking is near twice its frequency and strong enough (a/g ≳ 4ζ):
  Faraday waves (Benjamin & Ursell 1954). g_eff is clamped to [0.2 g, 3 g], away from free fall and violent jolts
  where a linear model no longer applies (lift-off, §5, takes over below −g).
- **Imperfection seed.** In an ideal tank, vertical shaking cannot start waves on a flat surface; it only amplifies
  waves already there. Real tanks always have tiny disturbances (the meniscus, slight misalignment). ε·a_up with
  ε ≈ 10⁻³ reproduces that seed: a few tenths of a millimetre, invisible on its own, which the parametric term then
  amplifies only at the right frequency and strength. A still tank receives exactly nothing.
- **Vertical response** (phenomenological). Linear theory has no direct coupling from vertical motion to the
  symmetric modes, yet liquid in a hand-held container reacts at once: the meniscus and boundary layer are dragged
  with the walls, and a hand never moves exactly vertically. F = c·w·ℓ·k·tanh(kh)·a_up holds the mode at
  β = c·w·ℓ·a_up/g_eff under steady acceleration: a fraction c of the half width ℓ per g, edges up when lifting.
  The weight w = (2/m)² for a box, (λ₁/λₙ)² for a cylinder, gives shorter modes less.
- **Rotation coupling** (heuristic). When the tank rotates, its walls at the surface move relative to the liquid's
  centre. Treating the liquid at half its depth as a point on that lever arm, angular acceleration α adds (h/2)·α of
  tangential acceleration, scaled by a coupling factor (0 disables it). Not part of the linear theory.

## 5. Lift-off and landing (`LiftOffMath`)

Relative to the container the liquid accelerates by −(g + a_up) along world up. While a_up > −g the floor holds it.
When the container is pulled down faster than gravity (a quick downward flick, the top of a toss), the liquid floats
up in free flight and falls back when the container slows. It moves as one slug, stops inelastically against the
top, and lands without a bounce: the impact goes into the lowest symmetric mode instead (rate −s·v), so the centre
jumps up and the edges dip, like the jet when a bottle is slammed down. Semi-implicit Euler, like the modes.

## 6. Integration (`SloshIntegrator`)

Each mode is stepped with semi-implicit (symplectic) Euler: the rate first, then the amplitude with the new rate. It
is stable for ωΔt < 2 and accurate at the ωΔt ≤ 0.1 used here (about 60 steps per period; a cup sloshes at
ω ≈ 21 rad/s, a box tank's 7th mode at ≈ 14 rad/s). Sub-steps are at most min(1/240 s, 0.1/ω) and are chosen by
time, not by frame, so the result does not depend on the frame rate.

## References

- Abramowitz, M. & Stegun, I. (1964). *Handbook of Mathematical Functions*.
- Bäuerlein, B. & Avila, K. (2021). Phase lag predicts nonlinear response maxima in liquid-sloshing experiments.
  *Journal of Fluid Mechanics* 925.
- Benjamin, T. B. & Ursell, F. (1954). The stability of the plane free surface of a liquid in vertical periodic
  motion. *Proc. R. Soc. A* 225.
- Dodge, F. T. (2000). *The New "Dynamic Behavior of Liquids in Moving Containers"*. Southwest Research Institute.
- Faltinsen, O. M. & Timokha, A. N. (2009). *Sloshing*. Cambridge University Press.
- Keulegan, G. H. (1959). Energy dissipation in standing waves in rectangular basins. *J. Fluid Mech.* 6.
- Lamb, H. (1932). *Hydrodynamics*, 6th ed.
- Press, W. H. et al. (1992). *Numerical Recipes in C*, 2nd ed.
- Stephens, D. G., Leonard, H. W. & Perry, T. W. (1962). Investigation of the damping of liquids in right-circular
  cylindrical tanks. NASA TN D-1367.
