# Changelog

All notable changes to this package are documented in this file.

## [Unreleased]
### Added
- Liquid shaders (`LiquidSurface`, `LiquidBody`) drawing a closed liquid mesh with a ray-traced free surface,
  Beer–Lambert absorption, refraction, reflections and foam; a `Glass` shader.
- `LiquidSlosh`: volume-preserving fill in tilted containers, linear sloshing modes for boxes and for lathed
  containers (cups, bottles), viscous damping from `LiquidPreset`, vertical response, Faraday waves and lift-off.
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

### Changed
- The slosh math is split by topic into `SloshMath`, `BoxModes`, `CylinderModes`, `SloshForcing`, `SloshDamping`,
  `SloshIntegrator` and `LiftOffMath`; the shader include into `LiquidContainer`, `LiquidWaves`, `LiquidFoam` and
  `LiquidOptics` (still included through `LiquidCommon.hlsl`).

## [0.1.0] - 2026-12-04
### Added
- Package skeleton with runtime, editor and test assemblies.
- Tank contract interfaces: `ITankMotionSource`, `ITankVolume`, `IWaterSurface`.
- Transform-driven tank motion state, box tank volume, drag controller and scripted motion.
