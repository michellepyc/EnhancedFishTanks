using EnhancedFishtanks.Liquid;
using UnityEngine;

namespace EnhancedFishtanks.Tank
{
    /// <summary>
    /// One-stop water and wall queries for fish (boids), all in the tank's LOCAL space: where the walls are, how deep
    /// a point is below the (sloshing) water surface, and ready-made "keep inside" and "steer away" helpers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Put it on the tank's root (the object with the <see cref="BoxTankVolume"/> or <see cref="LatheTankVolume"/>
    /// and the <see cref="LiquidSlosh"/>), next to the fish script. Fish positions and velocities are passed in and
    /// returned in that object's local space, the space a flocking script usually works in when its fish are children
    /// of the tank.
    /// </para>
    /// <para>
    /// It is a convenience layer over the frozen contract (<see cref="ITankVolume"/>, <see cref="IWaterSurface"/>):
    /// nothing here is needed to use the tank, and nothing in the contract changes. With a <see cref="LiquidSlosh"/>
    /// the depth follows the actual waves (<see cref="LiquidSlosh.SurfaceHeightOffset"/>) rather than only the mean
    /// plane, and fish also stay above liquid that has lifted off the floor. Cosmetic ripples are not included.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class FishTankWater : MonoBehaviour
    {
        [Tooltip("Extra clearance (m) fish keep below the water surface, on top of the margin they ask for.")]
        [SerializeField]
        private float _surfaceClearance = 0.01f;

        // Attempts RandomPointUnderwater makes before returning the deepest point found.
        private const int SpawnAttempts = 32;

        private ITankVolume _volume;
        private IWaterSurface _surface;
        private LiquidSlosh _slosh;
        private bool _hasLoggedMissing;

        /// <summary>The inner (water-holding) volume's bounds in local space: use it like a tank bounding box.</summary>
        public Bounds InnerBounds => IsReady() ? _volume.LocalBounds : new Bounds(Vector3.zero, Vector3.zero);

        /// <summary>
        /// How far below the water surface a local point is (m): positive under water, negative above it. Follows the
        /// sloshing waves when the tank has a <see cref="LiquidSlosh"/>; measured straight up in world space.
        /// </summary>
        public float DepthBelowSurface(Vector3 localPosition)
        {
            return IsReady() ? WorldDepth(transform.TransformPoint(localPosition)) : 0f;
        }

        /// <summary>
        /// True if a local point is inside the tank and at least <paramref name="margin"/> metres below the surface.
        /// </summary>
        public bool IsUnderwater(Vector3 localPosition, float margin = 0f)
        {
            if (!IsReady())
            {
                return false;
            }

            Vector3 world = transform.TransformPoint(localPosition);
            return WorldDepth(world) > margin && _volume.SignedDistanceToWall(world, out _) > 0f && AboveUnderside(world, 0f);
        }

        /// <summary>
        /// Keeps a fish inside the water: at least <paramref name="margin"/> metres from every wall, below the surface
        /// (plus the clearance), and above the underside of liquid that has lifted off the floor. Moves the position
        /// back when needed and bounces the velocity off whatever it hit, like clamping to a bounding box. Both are in
        /// local space.
        /// </summary>
        /// <returns>True if the fish had to be moved.</returns>
        public bool KeepInside(ref Vector3 localPosition, ref Vector3 localVelocity, float margin)
        {
            if (!IsReady())
            {
                return false;
            }

            Vector3 world = transform.TransformPoint(localPosition);
            Vector3 velocity = transform.TransformDirection(localVelocity);
            bool moved = false;

            // Walls (box, cup or bottle shape): back to the nearest allowed point, velocity reflected off the wall.
            if (_volume.SignedDistanceToWall(world, out Vector3 inward) < margin)
            {
                world = _volume.ClosestPointInside(world, margin);
                float into = Vector3.Dot(velocity, inward);
                if (into < 0f)
                {
                    velocity -= 2f * into * inward;
                }

                moved = true;
            }

            // Water surface: stay below it, heading down.
            float required = margin + _surfaceClearance;
            float depth = WorldDepth(world);
            if (depth < required)
            {
                world.y -= required - depth;
                velocity.y = -Mathf.Abs(velocity.y);
                moved = true;
            }

            // Liquid floating off the floor: stay above its underside, heading up.
            if (!AboveUnderside(world, margin))
            {
                world.y = _slosh.BottomPoint.y + margin;
                velocity.y = Mathf.Abs(velocity.y);
                moved = true;
            }

            if (moved)
            {
                localPosition = transform.InverseTransformPoint(world);
                localVelocity = transform.InverseTransformDirection(velocity);
            }

            return moved;
        }

        /// <summary>
        /// A soft steering push (local space) away from anything closer than <paramref name="edgeMargin"/>: the
        /// nearest wall, the water surface, and the underside of floating liquid. Add it to the fish's velocity each
        /// step; <paramref name="strength"/> is the push per step.
        /// </summary>
        public Vector3 AvoidanceSteering(Vector3 localPosition, float edgeMargin, float strength)
        {
            if (!IsReady())
            {
                return Vector3.zero;
            }

            Vector3 world = transform.TransformPoint(localPosition);
            Vector3 steer = Vector3.zero;
            if (_volume.SignedDistanceToWall(world, out Vector3 inward) < edgeMargin)
            {
                steer += inward * strength;
            }

            if (WorldDepth(world) < edgeMargin + _surfaceClearance)
            {
                steer += Vector3.down * strength;
            }

            if (!AboveUnderside(world, edgeMargin))
            {
                steer += Vector3.up * strength;
            }

            return transform.InverseTransformDirection(steer);
        }

        /// <summary>
        /// A random local point inside the water, at least <paramref name="margin"/> from the walls and below the
        /// surface by the margin plus clearance (for spawning fish). Deterministic for a seeded
        /// <paramref name="random"/>; if no try qualifies, the deepest point found is returned.
        /// </summary>
        public Vector3 RandomPointUnderwater(float margin, System.Random random)
        {
            if (!IsReady())
            {
                return Vector3.zero;
            }

            Vector3 best = transform.position;
            float bestDepth = float.MinValue;
            for (int attempt = 0; attempt < SpawnAttempts; attempt++)
            {
                Vector3 world = _volume.RandomPointInside(margin, random);
                float depth = WorldDepth(world);
                if (depth > margin + _surfaceClearance && AboveUnderside(world, margin))
                {
                    return transform.InverseTransformPoint(world);
                }

                if (depth > bestDepth)
                {
                    bestDepth = depth;
                    best = world;
                }
            }

            return transform.InverseTransformPoint(best);
        }

        private void Awake()
        {
            _volume = GetComponent<ITankVolume>();
            _surface = GetComponent<IWaterSurface>();
            // Optional: the actual sloshing surface and lift-off; without it the mean plane is used.
            _slosh = GetComponent<LiquidSlosh>();
            IsReady();
        }

        /// <summary>True once the tank volume and water surface are known; logs once if they are missing.</summary>
        private bool IsReady()
        {
            if (_volume != null && _surface != null)
            {
                return true;
            }

            if (!_hasLoggedMissing)
            {
                Debug.LogError("FishTankWater needs a tank volume and a water surface (e.g. LiquidSlosh) on the same " +
                               "object.", this);
                _hasLoggedMissing = true;
            }

            return false;
        }

        /// <summary>Depth of a world point below the water surface (m), positive under water.</summary>
        private float WorldDepth(Vector3 world)
        {
            if (_slosh == null)
            {
                return _surface.SignedDepth(world);
            }

            // The actual surface: the level rest plane through the surface point plus the slosh waves there.
            return _slosh.SurfacePoint.y + _slosh.SurfaceHeightOffset(world) - world.y;
        }

        /// <summary>False only when liquid has lifted off the floor and the point is within the margin of its underside.</summary>
        private bool AboveUnderside(Vector3 world, float margin)
        {
            return _slosh == null || _slosh.LiftGap <= 0f || world.y >= _slosh.BottomPoint.y + margin;
        }

        private void OnValidate()
        {
            // Non-negative; beyond 10 cm fish would avoid the top of a small cup entirely.
            _surfaceClearance = Mathf.Clamp(_surfaceClearance, 0f, 0.1f);
        }
    }
}
