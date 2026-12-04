# Enhanced Fishtanks

Movable fish tanks and liquid containers for the Universal Render Pipeline (Unity 2022.3).

A tank reads its motion only from its Transform, so it can be dragged, animated or scripted without a
Rigidbody. The package exposes three interfaces that agents such as fish can consume:

| Interface | Implemented by | Purpose |
|---|---|---|
| `ITankMotionSource` | `TankMotionState` | Velocity, acceleration, angular velocity and an agitation envelope |
| `ITankVolume` | `BoxTankVolume` | Signed distance to the inner walls, closest point and random point inside |
| `IWaterSurface` | `LiquidSlosh` | The mean water surface plane, fill level and signed depth |

## Assemblies

| Assembly | Contents |
|---|---|
| `EnhancedFishtanks.Runtime` | Interfaces, math, tank, liquid, container and input components |
| `EnhancedFishtanks.Editor` | Inspectors and editor utilities |
| `EnhancedFishtanks.Tests.EditMode` / `.PlayMode` | Unit and integration tests |

Full documentation of components, customization and known limitations is added with version 1.0.0.
