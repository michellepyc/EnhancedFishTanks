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
- **Every mode** integrates to zero over the tank, so sloshing never changes the volume. The even modes (m = 2, 4)
  are not simulated: no horizontal push excites them.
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
- **Lathed containers** (cups, bottles) use the cylinder modes with the radius of the free surface at its current
  height. A tilted lathe's level ellipse is mapped onto a circle of that radius.
- **Bessel functions** use the rational and asymptotic approximations of Press et al., *Numerical Recipes*
  (`bessj1`), absolute error about 1e-8, identical in C# and HLSL.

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
  ζ = c·η_wall/L, the amplitude-dependent damping used in equivalent mechanical models, with c = 8 (tuned by eye).
- The total is capped at `SloshMath.MaximumDampingRatio` = 100. Past ζ = 1 a mode no longer swings but creeps back,
  its slow root taking about 2ζ/ω: thick honey (ν = 0.15 m²/s) in the demo bottle reaches ζ ≈ 30 in its first mode,
  so a jerk settles over about 3 s. The cap only stops runaway values in the shortest modes. APPROXIMATE: the bulk term
  is a weak-damping formula, and in this creeping regime it makes the decay about twice as slow as Lamb's exact
  g/(2νk).
- **Levelling of very viscous liquids** (`SloshDamping.LevellingTime`, `ViscousLean`; Lamb 1932, §349; Orchard 1962):
  once viscosity dominates, a disturbed surface no longer oscillates but creeps back to level. In deep liquid the slow
  decay rate is g/(2νk), so τ = 2νk/g. In a shallow layer (kh below about 1) the flow is a thin film and slower, τ =
  3ν/(g·h³·k²). `LiquidSlosh` takes the longer of the two along each axis, with k of the first mode: after a tilt the
  surface first turns with the container, then its tilt angle relaxes to level as e^(−t/τ). This is shown as extra
  first-mode amplitude, which integrates to zero, so the volume is kept. The max slope does not limit it, only the room
  to the top and the floor of the container does. Water and oil level within microseconds (no visible effect). Thick
  honey (ν = 0.15 m²/s) in the demo bottle takes about 1.4 s. APPROXIMATE: the lean has the first mode's shape (a cosine
  or Bessel bump) rather than being a plane, and the two limits are joined by taking the larger.

## 4. Rotation coupling (`SloshMath.RotationCoupling`)

When the tank rotates, its walls at the surface move relative to the liquid's centre. Treating the liquid at half its
depth as a point on that lever arm, angular acceleration α adds (h/2)·α of tangential acceleration, scaled by a
coupling factor of 0.5. A heuristic, not part of the linear theory.

Vertical motion is not modelled: lifting or lowering a container leaves the surface level, as in the linear
ideal-fluid theory, and gravity is the constant g. (Faraday waves, a vertical response and liquid lifting off the
floor were left out to keep the model small.)

## 5. Integration (`SloshIntegrator`)

Each mode is stepped with semi-implicit (symplectic) Euler: the rate first, then the amplitude with the new rate. The
damping acts on the new rate and is solved for it (β̇ ← (β̇ + (F − ω²β)Δt)/(1 + 2ζωΔt)), so a heavily damped mode
cannot overshoot or blow up whatever ζ is; for water's small ζ this is the same as the explicit step. It is stable for
ωΔt < 2 and accurate at the ωΔt ≤ 0.1 used here (about 60 steps per period; a cup sloshes at
ω ≈ 21 rad/s, a box tank's 7th mode at ≈ 14 rad/s). Sub-steps are at most min(1/240 s, 0.1/ω) and are chosen by
time, not by frame, so the result does not depend on the frame rate.

## 6. How `LiquidSlosh` puts it together

`LiquidSlosh` is the conductor. What differs between a box and a cup or bottle lives in a `SloshShape`
(`BoxSloshShape`, `LatheSloshShape`); the modes along one axis are a `SloshAxis`. Every frame at execution order −100,
after `TankMotionState` has measured the tank at −200:

1. **Rest level.** The liquid's volume is fixed (set by `FillLevel01` as the fill of the upright container, changed
   only by pouring). For the current tilt the level plane that encloses exactly that volume is solved again when the
   orientation, fill or shape changed (§7).
2. **Free surface.** Two horizontal slosh axes: the tank's X projected onto the horizontal plane and the direction
   at right angles to it. The shape finds where the container's axis crosses the surface and how far the surface
   reaches along each axis, which grows when the container tilts.
3. **Modes.** The shape sets each axis's modes for this frame: a box its odd modes m = 1, 3, 5, 7 over the surface's
   chords (§1); a cup or bottle the four cylinder modes with R the radius of its free surface, narrower in a bottle's
   shoulder (§2). Each is a damped oscillator with ω² = g·k·tanh(kh).
4. **Step.** Each axis is driven by the tank's exact per-frame change in velocity (no impulse lost, no filter lag) plus
   the rotation coupling of §4. Damping per mode: the physical viscous damping (§3), a small residual game-feel term
   (damping ratio 0.05) for what the formulas omit (surface tension, the contact line), and the amplitude term for
   run-up and breaking. Big sloshes die within a swing or two, short waves faster than long ones, small sway lingers. A
   liquid too thick to slosh also leans with the container after a tilt and then flows level (§3).
5. **Soft limits** on what is displayed (the simulated state is untouched): the slosh's slope bound Σ|βₘ|·max|ψₘ|·kₘ
   stays below tan(max slope), and the rise bound Σ|βₘ|·max|ψₘ| of slosh and lean together stays below the room to
   the top and to the floor, so the container never cuts the surface off. A thick liquid's lean is exempt from the
   slope bound, so it can follow the container's tilt. Every mode integrates to zero, so the shown surface keeps the
   volume.
6. **Publish.** `SurfacePlane` is the least-squares mean plane; `SurfaceHeightOffset` gives the actual wavy surface
   (the same one the shaders draw, minus cosmetic ripples). Every tank owns its own state.

## 7. The level in a tilted container (`FillMath`, `LiquidLevel`, `ContainerShape`)

In the container's local frame world up becomes a unit vector u, and the liquid fills u·p ≤ L. The volume on that
side, V(L), rises monotonically from 0 to full as L goes from the container's lowest to its highest point, so the
level for a given volume is found by bisection.

- **Box:** V(L) is exact, from the corner formula for a box cut by a plane (a third-order finite difference of
  max(0, t)³/6), falling back to the 2-D or 1-D form when u has zero components. Double precision, because the
  formula cancels large terms.
- **Lathe:** the container is cut into slices along its axis. Each slice is a disc whose part below the line
  u·p ≤ L is a circular segment, integrated exactly across the slice with the segment area's antiderivative, so the
  result has no stair-steps as the container passes through upright.
- **Bookkeeping:** `LiquidLevel` keeps the volume as a double (many small pours into a big tank are not lost to
  rounding) and caches solves until the orientation changes by more than 0.01°, the shape or the volume changes.
- **Lathe walls** (`LatheMath.SignedDistance`): R(y) − r is a horizontal distance, a little larger than the true
  distance to a sloping wall such as a bottle's shoulder, with the normal taken as horizontal. Exact for straight
  sides.

## 8. Measuring motion (`MotionMath`, `TankMotionState`)

`TankMotionState` is the single owner of per-frame motion. Whatever moves the tank (drag, scripted shake, animation,
a parent) runs at −300; at −200 it turns the new pose into velocity, filtered acceleration, angular velocity and an
agitation envelope, which the liquid (−100) and the fish (0) then share. No Rigidbody is used.

- **Measurement point.** Motion is measured at the liquid centre, so a tank rotating about an off-centre pivot
  captures the tangential and centripetal acceleration of its liquid without extra terms.
- **Frame-rate independent smoothing.** A low-pass step y += α(x − y) with α = 1 − exp(−Δt/τ) is the exact
  discretisation of dy/dt = (x − y)/τ, so two short steps equal one long one (a fixed α per frame would not).
- **Agitation envelope.** An attack/release peak follower, as in audio compressors: it reacts within a few frames to
  a shake and decays slowly, so values driven by it do not flicker as acceleration swings through zero.

## 9. Pouring (`OpeningMath`, `LiquidPour`)

- **Head.** For each opening, h is the height of the sloshing surface (waves included) above the opening's lowest
  edge point, so waves spill over a rim in bursts.
- **Flow.** Over an edge (a weir): Q = C_d·⅔·w·√(2g)·h^1.5, w the width of the edge under water (a rectangle's whole
  lowest edge; a circle's widest chord below the surface). Through an opening entirely under the surface (an
  orifice, e.g. an upturned bottle's neck): Q = C_d·A·√(2gd), d the depth of its centre, halved for the air that has
  to bubble back in (the glug). C_d ≈ 0.62 for a sharp edge (Henderson, *Open Channel Flow*, ch. 6). Never more than
  the whole opening passing liquid at √(2gh).
- **Viscosity** (APPROXIMATE): both formulas assume a thin liquid; the flow is scaled by 1/(1 + ν/ν½) with
  ν½ = 2·10⁻⁴ m²/s, tuned so honey trickles while oil still pours.
- **Held film** (APPROXIMATE): surface tension holds about 2 mm above a rim (a glass can be filled 2–3 mm over its rim;
  water's capillary length √(σ/ρg) ≈ 2.7 mm). Pouring stops there; otherwise the h^1.5 flow, with a round lip's
  spilling chord narrowing too, would trickle for tens of seconds.
- **No overshoot.** One step never removes more than lies above the edge.
- **Stream.** The liquid leaves at 0.6·√(2gh): outwards over an edge, or straight out of a submerged opening. Its
  path is traced in 40 ballistic steps of 0.02 s. The first step that passes inwards through another container's
  opening delivers the liquid there at once (what a full container cannot take is lost); a step ending inside a pick
  proxy without passing an opening hit glass; the floor ends the rest. It is drawn as a round jet of diameter
  2√(Q/(πv)), coloured by §10.

## 10. Cosmetic effects (`LiquidEffectsMath`)

None of this feeds back into the slosh; the physics only makes the cosmetics behave plausibly.

- **Ripples:** three short waves (2.6, 1.7 and 1.1 cm) in fixed directions in the container's frame, with the
  capillary-gravity dispersion ω² = gk + (γ/ρ)k³ (deep water, γ/ρ ≈ 7.3·10⁻⁵ m³/s² for water). Amplitudes come from a
  small steepness a·k, so they show as moving glints, sub-millimetre in height. Viscosity damps a wave at 2νk²
  (Lamb 1932, §348); the factor ω/(ω + 2νk²) is about 1 for water, 0.8 for oil and below 0.2 for honey.
- **Foam:** an amount from 0 to 1. Each liquid keeps its preset's resting foam (a soda's head, water's meniscus);
  shaking adds more above an agitation threshold. The renderer smooths it with a fast attack and the preset's foam lifetime as release.
- **Stream colour:** opacity is the mean over the channels of 1 − exp(−σ_c·d), at least 0.3; each channel darkens by
  its transmittance (as the body shader does), and the clearer the layer, the more it shows the white of reflected
  light, by the square of its clearness. Water gives a pale glint, cola dark brown.

## 11. Rendering (`LiquidRenderer`, shaders)

The liquid is one closed, container-shaped mesh drawn twice. **LiquidSurface** (back faces, queue Transparent−2)
intersects each view ray with the surface plane, refines the hit onto the wavy surface with a few Newton-like steps,
and shades it only if the hit is inside the container, so the surface never shows through the side walls (the
classic artifact of the plain back-face trick); it writes that depth so opaque objects sort against it.
**LiquidBody** (front faces, Transparent−1) shades the liquid seen through the walls, clipped above the surface.

- **Shape in the shader** (`LiquidContainer.hlsl`): a box's half extents, or a lathe's 16 radii in four `float4`s,
  switched by a uniform branch (no extra variants). The inside test is exact; the distance a ray travels to the
  walls uses a lathe's widest cylinder, which over-estimates on a bottle's shoulder (slightly too dense there).
- **Absorption** (Beer–Lambert, `LiquidOptics.hlsl`): T = exp(−σ·tint·d) per channel over the length of liquid the
  ray crosses, up to the nearest opaque object, so fish fade with depth. The colour is the hue that survives (thin
  cola is red at the edges), darkened by the tint's alpha (a near-black core).
- **Surface:** Schlick fresnel with F0 ≈ 0.02, the environment reflection, foam and the main light.
- **Refraction:** the opaque background is sampled at a screen offset from the view-space normal, unless that sample
  lands on something in front of the liquid. Only the opaque scene bends. The liquid replaces what is behind it with
  that bent background, and measures its thickness at the same bent sample. Otherwise the straight view would show
  through next to the bent one, and the opacity would keep the unbent outline of a fish while its colour moved: a
  halo and a doubled image. The opaque texture must not be downsampled, or everything seen through the liquid is
  blurred.
- **Glass:** almost invisible looking straight through, more reflective at grazing angles; drawn after the liquid.
  The liquid writes no depth, so glass behind it is veiled by the liquid's opacity.
- **SRP Batcher:** everything per-material is in one `UnityPerMaterial` buffer without arrays; each renderer gets its
  own material instance instead of a MaterialPropertyBlock.

## References

- Abramowitz, M. & Stegun, I. (1964). *Handbook of Mathematical Functions*.
- Bäuerlein, B. & Avila, K. (2021). Phase lag predicts nonlinear response maxima in liquid-sloshing experiments.
  *Journal of Fluid Mechanics* 925.
- Dodge, F. T. (2000). *The New "Dynamic Behavior of Liquids in Moving Containers"*. Southwest Research Institute.
- Faltinsen, O. M. & Timokha, A. N. (2009). *Sloshing*. Cambridge University Press.
- Henderson, F. M. (1966). *Open Channel Flow*. Macmillan.
- Keulegan, G. H. (1959). Energy dissipation in standing waves in rectangular basins. *J. Fluid Mech.* 6.
- Lamb, H. (1932). *Hydrodynamics*, 6th ed.
- Orchard, S. E. (1962). On surface levelling in viscous liquids and gels. *Applied Scientific Research A* 11.
- Press, W. H. et al. (1992). *Numerical Recipes in C*, 2nd ed.
- Stephens, D. G., Leonard, H. W. & Perry, T. W. (1962). Investigation of the damping of liquids in right-circular
  cylindrical tanks. NASA TN D-1367.
