# Changelog

All notable changes to this package are documented in this file.

## [Unreleased]
### Added
- Liquid shaders (`LiquidSurface`, `LiquidBody`) drawing a closed liquid mesh with a ray-traced free surface,
  Beer–Lambert absorption, refraction, reflections and foam; a `Glass` shader.
- `LiquidSlosh`: volume-preserving fill in tilted containers, linear sloshing modes for boxes and for lathed
  containers (cups, bottles) driven by the container's motion, and viscous damping from `LiquidPreset`.
- `LiquidRenderer` (per-container materials) and `LiquidPreset` assets for describing a liquid (the demo has water,
  oil, honey and soda).
- `LatheTankVolume`, `LatheProfile` and `LatheContainerMesh` for cups and bottles; open faces on box tanks
  (`ITankOpenings`).
- `LiquidPour`: liquid leaves through openings (weir and orifice flow), falls as a drawn stream and fills the
  containers it lands in.
- `FishTankWater`: tank-local helpers for fish (depth below the waves, keep inside, steering, spawn points) and access
  to the motion, surface, walls and amount of liquid.
- Editor: mesh baking with out-of-date warnings, and a `LiquidSlosh` inspector with fill buttons and a live readout.
- `Documentation~/Physics.md`: the models, sources and approximations behind the code.
- `LiquidOverrides`: one container's own liquid colour and viscosity on top of a shared `LiquidPreset`, editable live
  while playing.
- `FishTankWater.KeepInside` and `RandomPointUnderwater` take separate wall and surface margins, so an object such
  as an ice cube can float at the top without its corners passing through the glass.
- Viscous levelling: a liquid too thick to slosh (such as thick honey) leans with its container after a tilt and
  flows level over a time set by its viscosity (`SloshDamping.LevellingTime`).

### Changed
- The slosh math is split by topic into `SloshMath`, `BoxModes`, `CylinderModes`, `SloshDamping`,
  `SloshIntegrator` and `SloshAxis`; `LiquidSlosh` keeps box-versus-lathe differences in `SloshShape`. The shader
  include is split into `LiquidContainer`, `LiquidWaves`, `LiquidFoam` and `LiquidOptics` (still included through
  `LiquidCommon.hlsl`).
- The slosh is limited to what the demos need: vertical shaking no longer moves the surface (no Faraday waves or
  vertical response) and liquid no longer lifts off the floor; `LiquidSlosh` drops its debug-only properties.
- `TankDragController` ignores clicks while Shift is held, leaving Shift-clicks to other tools.
- Slosh damping is integrated implicitly and capped at ζ = 100 (was 2): very viscous liquids creep back over seconds
  after a jerk instead of settling within a fraction of a second.
- The demo Honey preset is thick honey (ν = 0.15 m²/s, was 2e-3), so it lags behind tilts, and has no foam.
- The Inspector groups each component's settings under headers, with sliders where the range is fixed, and the
  components are listed under Enhanced Fishtanks in Add Component. Settings that were never changed from their defaults
  are now fixed: the drag controller's spring, key tilt rate, sub-step and pick distance; the motion state's sampling
  interval, acceleration smoothing, agitation envelope and gizmo scale; and the slosh's residual damping, amplitude
  damping and rotation coupling. `FishTankWater` drops its surface clearance: fish keep exactly the margin they ask for
  from the walls and the surface.
- The pure math lives in `Runtime/Physics` (was `Runtime/Core`), grouped into one file per topic: nine files instead of
  seventeen, with the same classes. `TankDragController` and `DesktopInput` move into `Runtime/Tank` and the
  `EnhancedFishtanks.Tank` namespace (was `Input`), and `IContainerMeshSource` into `ContainerMeshStatus.cs`.
- The shaders include their helper files by relative path, so the shader folder works wherever it is placed.
- `LiquidEffectsMath` keeps its own file, so every file in `Runtime/Physics` is named after what it holds. The demo
  HUD formats its numbers directly instead of caching 20 000 strings, and fields with an Inspector `[Range]` are no
  longer clamped a second time in `OnValidate`.

### Fixed
- `FishTankWater.KeepInside` no longer pushes a fish out through the floor when there is too little liquid to keep it
  under the surface; the walls take priority.
- Objects inside the liquid no longer show a halo and a doubled outline: the liquid draws the refracted background
  itself and measures its thickness where that background is sampled; the demo URP asset no longer downsamples the
  opaque texture.

## [0.1.0] - 2026-12-04
### Added
- Package skeleton with runtime, editor and test assemblies.
- Tank contract interfaces: `ITankMotionSource`, `ITankVolume`, `IWaterSurface`.
- Transform-driven tank motion state, box tank volume, drag controller and scripted motion.
