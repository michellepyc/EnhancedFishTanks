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

The surface follows the actual waves, the walls follow the real shape (box, cup or bottle), and fish also stay above
water that has lifted off the floor after a hard downward jerk. Example, inside a boids script on the tank root:

```csharp
using EnhancedFishtanks.Tank;

FishTankWater water = GetComponent<FishTankWater>();
Bounds tankBounds = water.InnerBounds;                                        // local space
Vector3 start = water.RandomPointUnderwater(0.03f, new System.Random(1));       // spawn

// each physics step, per fish (position and velocity in local space):
velocity += water.AvoidanceSteering(position, edgeMargin, turnFactor);          // soft steering
water.KeepInside(ref position, ref velocity, 0.03f);                            // hard limit + bounce
```

Sizes are in metres: the default tank is 1.0 × 0.6 × 0.5 m, the bottle 25 cm tall, the cup 10 cm.

## Assemblies

| Assembly | Contents |
|---|---|
| `EnhancedFishtanks.Runtime` | Interfaces, math, tank, liquid, container and input components |
| `EnhancedFishtanks.Editor` | Inspectors and editor utilities |
| `EnhancedFishtanks.Tests.EditMode` / `.PlayMode` | Unit and integration tests |

Full documentation of components, customization and known limitations is added with version 1.0.0.
