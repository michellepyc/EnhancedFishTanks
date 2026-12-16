# Enhanced Fishtanks

Movable fish tanks and liquid containers for the Universal Render Pipeline (Unity 2022.3).

A tank reads its motion only from its Transform, so it can be dragged, animated or scripted without a
Rigidbody. The package exposes three interfaces that agents such as fish can consume:

| Interface | Implemented by | Purpose |
|---|---|---|
| `ITankMotionSource` | `TankMotionState` | Velocity, acceleration, angular velocity and an agitation envelope |
| `ITankVolume` | `BoxTankVolume`, `LatheTankVolume` | Signed distance to the inner walls, closest point and random point inside |
| `IWaterSurface` | `LiquidSlosh` | The mean water surface plane, fill level and signed depth |

## Using the tank from fish (boids)

`FishTankWater` (on the Tank, Bottle and Cup prefab roots) wraps the three interfaces into a few calls in the tank's
**local** space, the space a flocking script works in when its fish are children of the tank:

| Call | Use it for |
|---|---|
| `InnerBounds` | The water-holding box (local), instead of a mesh's bounds |
| `DepthBelowSurface(localPos)` | Metres below the sloshing water surface (negative = above it) |
| `IsUnderwater(localPos, margin)` | Inside the walls and at least `margin` below the surface |
| `KeepInside(ref pos, ref vel, margin)` | Clamp to walls + surface and bounce the velocity (replaces a box clamp) |
| `AvoidanceSteering(localPos, edgeMargin, strength)` | Soft push away from walls and surface (add to velocity) |
| `RandomPointUnderwater(margin, random)` | Spawn point in the water |
| `Motion` | The tank's `ITankMotionSource`: velocity, acceleration (gravity excluded), angular velocity, `Agitation` |
| `FillLevel01` (get/set) | How full the tank is, 0–1, as the fill of the upright tank (the amount of liquid, kept when tilted) |
| `LiquidVolume`, `MaximumVolume` | Liquid in the tank and when full (m³; 1 L = 0.001 m³) |
| `AddLiquid(m³)`, `RemoveLiquid(m³)` | Change the amount; each returns how much actually changed (capped at full and empty) |
| `Surface`, `Volume`, `Liquid` | The `IWaterSurface`, `ITankVolume` and `LiquidSlosh` behind it, for anything not wrapped here |

The surface follows the actual waves and the walls follow the real shape (box, cup or bottle). Example, inside a
boids script on the tank root:

```csharp
using EnhancedFishtanks.Tank;

FishTankWater water = GetComponent<FishTankWater>();
Bounds tankBounds = water.InnerBounds;                                        // local space
Vector3 start = water.RandomPointUnderwater(0.03f, new System.Random(1));       // spawn

// each physics step, per fish (position and velocity in local space):
velocity += water.AvoidanceSteering(position, edgeMargin, turnFactor);          // soft steering
water.KeepInside(ref position, ref velocity, 0.03f);                            // hard limit + bounce
```

Fish that are children of the tank reach all of it with one call, even from their own `Awake`:

```csharp
FishTankWater water = GetComponentInParent<FishTankWater>();
float stressInput = water.Motion.Agitation;  // smoothed, 0 at rest
water.FillLevel01 = 0.5f;                    // half the water; the surface moves at the next update
```

Changes to the liquid show from the next frame, and liquid above an opening of a tilted container pours out.

Sizes are in metres: the default tank is 1.0 × 0.6 × 0.5 m, the bottle 25 cm tall, the cup 10 cm.

## Editing in the Inspector

- **Liquid Slosh** has **Empty / Half / Full** buttons and, in play mode, a live readout: litres held and poured out,
  and the tank's agitation.
- **Box Tank Volume**, **Lathe Tank Volume** and the container mesh components warn when the baked glass or liquid no
  longer matches the settings (after changing a size, the open faces or a lathe profile) and offer a
  **Bake container meshes** button. A scene object's meshes go to a `Meshes` folder next to the scene; a prefab's
  next to the prefab.
- New liquids: **Create › Enhanced Fishtanks › Liquid Preset** (colour, viscosity, foam), then assign it on
  **Liquid Slosh**. New cup or bottle shapes: **Create › Enhanced Fishtanks › Lathe Profile**.
- One container's own colour and viscosity: add **Liquid Overrides** next to its **Liquid Slosh**. It starts from the
  preset's values, can be changed live in play mode, and leaves the shared preset asset untouched.

## Open faces and pouring

Every container knows its openings (`ITankOpenings`, optional beside the three interfaces above): a cup's mouth and a
bottle's neck come from the lathe profile, and a box tank has an **Open Faces** setting (top only by default; any of
the six faces can be opened). After changing the open faces, re-bake the container meshes
(select the container, then **Tools › Enhanced Fishtanks › Bake Container Meshes For Selection**) so the glass matches.

`LiquidPour` (on the Tank, Bottle and Cup prefab roots, next to `LiquidSlosh`) lets liquid out through the openings:

- Liquid leaves when the sloshing surface rises above the lowest point of a rim: a weir over the edge, or a glugging
  orifice once the opening is under the surface (an upturned bottle shoots it out along its neck), more slowly for
  viscous liquids. Pouring stops when only the film that surface tension holds (2 mm) is left above the rim.
- The stream falls under gravity and is drawn by the `Stream` child's line renderer, as wide as the jet and coloured
  as a thin layer of the liquid (water is a pale glint, cola dark). Assign **Floor** (e.g. the table) to end it there;
  otherwise it falls 1 m below the container.
- A stream that falls into another container's opening fills it at once; one that meets another container's glass
  stops there. Receivers are found through their trigger `PickProxy` on the `TankPick` layer, so every container that
  should catch liquid needs one (the prefabs have it). A full container takes no more.
- `PouredVolume` and `DeliveredVolume` total what left and what landed in other containers; the rest is lost. There
  is no refill.

Scripts can change the amount of liquid directly with `LiquidSlosh.AddLiquid(m³)` and `RemoveLiquid(m³)` (both return
how much was actually added or removed), or read `LiquidVolume` and `MaximumVolume`. `FillLevel01` stays the fill
fraction of the upright container.

To pour by hand, lift a container with a left-drag and tilt it with the arrow keys or a right-drag. `TankDragController`
limits the tilt to **Max Tilt Degrees** (50° by default, up to 150°); a bottle needs more than 90° to pour. Clicks with
Shift held are ignored, so other tools can use them.

## Code map

Each frame runs in this order: whatever moves the tank (`TankDragController` or `ScriptedTankMotion`, −300) →
`TankMotionState` measures it (−200) → `LiquidSlosh` moves the liquid (−100) → `LiquidRenderer` feeds the shaders
(−50) → `LiquidPour` and fish scripts (default order 0).

| Folder | Contents |
|---|---|
| `Runtime/Physics` | The interfaces and all the pure math (no components), tested in EditMode; see below |
| `Runtime/Tank` | `TankMotionState`, `BoxTankVolume`, `LatheTankVolume`, `FishTankWater`, `ScriptedTankMotion`, and the demo controls `TankDragController` and `DesktopInput` |
| `Runtime/Liquid` | `LiquidSlosh` (with `SloshShape`: box or cup/bottle), `LiquidPour`, `LiquidRenderer`, `LiquidPreset`, `LiquidOverrides` |
| `Runtime/Containers` | Glass and liquid mesh generation (`BoxContainerMesh`, `LatheContainerMesh`, `LatheProfile`), stale-mesh check |
| `Runtime/Shaders` | `LiquidSurface`, `LiquidBody` and `Glass` shaders |
| `Editor` | Mesh baking, bake warnings, the `LiquidSlosh` inspector |

The math in `Runtime/Physics`, one file per topic:

| File | Classes | Topic |
|---|---|---|
| `TankContracts.cs` | `ITankMotionSource`, `ITankVolume`, `IWaterSurface` | The interfaces fish and other agents read |
| `SloshMath.cs` | `SloshMath` | Shared constants, mode frequency ω² = g·k·tanh(kh), soft limits, rotation coupling |
| `SloshModes.cs` | `BoxModes`, `CylinderModes` | Wave shapes, wavenumbers and forcing for a box and for a cup or bottle (Bessel functions) |
| `SloshDynamics.cs` | `SloshAxis`, `SloshIntegrator`, `SloshDamping`, `ViscousLean` | Stepping the modes, their damping, and the slow levelling of a very thick liquid |
| `LiquidFill.cs` | `FillMath`, `LiquidLevel` | The level that keeps the volume in a tilted container |
| `ContainerGeometry.cs` | `ContainerShape`, `VolumeMath`, `LatheMath` | Container shapes and distances to a box's or a lathe's walls |
| `ContainerOpenings.cs` | `ContainerOpening`, `ITankOpenings`, `OpeningMath` | Openings, rims, pour rate and streams entering openings |
| `MotionMath.cs` | `MotionMath` | Velocity, acceleration and smoothing from Transform poses |
| `LiquidEffectsMath.cs` | `LiquidEffectsMath` | Agitation, ripples, foam and stream colour (cosmetic) |

The liquid shaders share `LiquidCommon.hlsl` (material properties and vertex stage), which includes one file per
topic: `LiquidContainer` (box or lathe inside test, ray exit distance), `LiquidWaves` (the sloshing surface),
`LiquidFoam` and `LiquidOptics` (absorption, reflection, refraction).

The code keeps short summaries and formulas; the reasoning, sources and approximations behind them are in
[`Documentation~/Physics.md`](Documentation~/Physics.md), and comments point to its sections (for example
`Physics.md §3` for damping).

## Assemblies

| Assembly | Contents |
|---|---|
| `EnhancedFishtanks.Runtime` | Interfaces, math, tank, liquid, container and input components |
| `EnhancedFishtanks.Editor` | Inspectors and editor utilities |
| `EnhancedFishtanks.Tests.EditMode` / `.PlayMode` | Unit and integration tests |
