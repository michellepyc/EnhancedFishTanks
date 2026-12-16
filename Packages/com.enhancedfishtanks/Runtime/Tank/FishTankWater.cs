using EnhancedFishtanks.Liquid;
using UnityEngine;

namespace EnhancedFishtanks.Tank
{
    /// <summary>
    /// One-stop access to a tank for fish (boids): water and wall queries in the tank's LOCAL space (where the walls
    /// are, how deep a point is below the sloshing water surface, ready-made "keep inside" and "steer away" helpers),
    /// the tank's motion, and reading or changing how much liquid it holds.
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
    /// plane. Cosmetic ripples are not included.
    /// </para>
    /// <para>
    /// The components behind it are exposed too (<see cref="Motion"/>, <see cref="Surface"/>, <see cref="Volume"/>,
    /// <see cref="Liquid"/>), found once on first use, so they can be read from any script's <c>Awake</c>. One
    /// <c>GetComponentInParent&lt;FishTankWater&gt;()</c> from a fish is enough to reach all of the tank.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    [AddComponentMenu("Enhanced Fishtanks/Fish Tank Water")]
    public sealed class FishTankWater : MonoBehaviour
    {
        // Attempts RandomPointUnderwater makes before returning the deepest point found.
        private const int SpawnAttempts = 32;

        private ITankVolume _volume;
        private IWaterSurface _surface;
        private LiquidSlosh _slosh;
        private ITankMotionSource _motion;
        private bool _hasFound;
        private bool _hasLoggedMissing;

        /// <summary>How the tank is moving (velocity, acceleration, angular velocity, agitation), or null.</summary>
        public ITankMotionSource Motion
        {
            get
            {
                Find();
                return _motion;
            }
        }

        /// <summary>The water surface (mean plane, fill level, signed depth), or null.</summary>
        public IWaterSurface Surface
        {
            get
            {
                Find();
                return _surface;
            }
        }

        /// <summary>The tank's inner walls (signed distance, closest point, random point), or null.</summary>
        public ITankVolume Volume
        {
            get
            {
                Find();
                return _volume;
            }
        }

        /// <summary>The liquid itself (slosh, volume, preset), or null if the surface is not a <see cref="LiquidSlosh"/>.</summary>
        public LiquidSlosh Liquid
        {
            get
            {
                Find();
                return _slosh;
            }
        }

        /// <summary>
        /// How full the tank is, 0–1, as the fill of the upright tank: it measures the amount of liquid, which tilting
        /// keeps. Setting it changes the amount; the surface moves at the next update. Liquid above an opening of a
        /// tilted tank pours out.
        /// </summary>
        public float FillLevel01
        {
            get => Surface != null ? _surface.FillLevel01 : 0f;
            set
            {
                if (Liquid != null)
                {
                    _slosh.FillLevel01 = value;
                }
            }
        }

        /// <summary>Liquid in the tank (m³); 1 litre is 0.001 m³.</summary>
        public float LiquidVolume => Liquid != null ? _slosh.LiquidVolume : 0f;

        /// <summary>Liquid the tank holds when full (m³).</summary>
        public float MaximumVolume => Liquid != null ? _slosh.MaximumVolume : 0f;

        /// <summary>Adds <paramref name="volume"/> m³ of liquid, up to full; returns how much was added.</summary>
        public float AddLiquid(float volume)
        {
            return Liquid != null ? _slosh.AddLiquid(volume) : 0f;
        }

        /// <summary>Removes <paramref name="volume"/> m³ of liquid, down to empty; returns how much was removed.</summary>
        public float RemoveLiquid(float volume)
        {
            return Liquid != null ? _slosh.RemoveLiquid(volume) : 0f;
        }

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
            return WorldDepth(world) > margin && _volume.SignedDistanceToWall(world, out _) > 0f;
        }

        /// <summary>
        /// Keeps a fish inside the water: at least <paramref name="margin"/> metres from every wall and below the
        /// surface. Moves the position back when needed and bounces the velocity off whatever it hit, like clamping
        /// to a bounding box. Both are in local space. With too little liquid for both, the walls win.
        /// </summary>
        /// <returns>True if the fish had to be moved.</returns>
        public bool KeepInside(ref Vector3 localPosition, ref Vector3 localVelocity, float margin)
        {
            return KeepInside(ref localPosition, ref localVelocity, margin, margin);
        }

        /// <summary>
        /// <see cref="KeepInside(ref Vector3, ref Vector3, float)"/> with separate margins: at least
        /// <paramref name="wallMargin"/> metres from every wall and <paramref name="surfaceMargin"/> below the surface.
        /// A large wall margin with a small surface margin lets an object such as an ice cube float at the top
        /// without its corners passing through the glass.
        /// </summary>
        /// <returns>True if the fish had to be moved.</returns>
        public bool KeepInside(ref Vector3 localPosition, ref Vector3 localVelocity, float wallMargin,
            float surfaceMargin)
        {
            if (!IsReady())
            {
                return false;
            }

            Vector3 world = transform.TransformPoint(localPosition);
            Vector3 velocity = transform.TransformDirection(localVelocity);
            bool moved = false;

            // Walls (box, cup or bottle shape): back to the nearest allowed point, velocity reflected off the wall.
            if (_volume.SignedDistanceToWall(world, out Vector3 inward) < wallMargin)
            {
                world = _volume.ClosestPointInside(world, wallMargin);
                float into = Vector3.Dot(velocity, inward);
                if (into < 0f)
                {
                    velocity -= 2f * into * inward;
                }

                moved = true;
            }

            // Water surface: stay below it, heading down.
            float depth = WorldDepth(world);
            if (depth < surfaceMargin)
            {
                world.y -= surfaceMargin - depth;
                velocity.y = -Mathf.Abs(velocity.y);
                moved = true;

                // The walls win: with too little liquid to hold the fish under, it rests against the glass rather
                // than being pushed out through it.
                if (_volume.SignedDistanceToWall(world, out _) < wallMargin)
                {
                    world = _volume.ClosestPointInside(world, wallMargin);
                }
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
        /// nearest wall and the water surface. Add it to the fish's velocity each step; <paramref name="strength"/> is
        /// the push per step.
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

            if (WorldDepth(world) < edgeMargin)
            {
                steer += Vector3.down * strength;
            }

            return transform.InverseTransformDirection(steer);
        }

        /// <summary>
        /// A random local point inside the water, at least <paramref name="margin"/> from the walls and from the
        /// surface (for spawning fish). Deterministic for a seeded
        /// <paramref name="random"/>; if no try qualifies, the deepest point found is returned.
        /// </summary>
        public Vector3 RandomPointUnderwater(float margin, System.Random random)
        {
            return RandomPointUnderwater(margin, margin, random);
        }

        /// <summary>
        /// <see cref="RandomPointUnderwater(float, System.Random)"/> with separate margins: at least
        /// <paramref name="wallMargin"/> from the walls and <paramref name="surfaceMargin"/> below the surface, the
        /// same limits <see cref="KeepInside(ref Vector3, ref Vector3, float, float)"/> keeps, so a fish never starts
        /// where it could not swim.
        /// </summary>
        public Vector3 RandomPointUnderwater(float wallMargin, float surfaceMargin, System.Random random)
        {
            if (!IsReady())
            {
                return Vector3.zero;
            }

            Vector3 best = transform.position;
            float bestDepth = float.MinValue;
            for (int attempt = 0; attempt < SpawnAttempts; attempt++)
            {
                Vector3 world = _volume.RandomPointInside(wallMargin, random);
                float depth = WorldDepth(world);
                if (depth > surfaceMargin)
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
            IsReady();
        }

        /// <summary>Finds the tank's components once (on first use, so other scripts may ask in their Awake).</summary>
        private void Find()
        {
            if (_hasFound)
            {
                return;
            }

            _volume = GetComponent<ITankVolume>();
            _surface = GetComponent<IWaterSurface>();
            // Optional: the actual sloshing surface; without it the mean plane is used.
            _slosh = GetComponent<LiquidSlosh>();
            _motion = GetComponent<ITankMotionSource>();
            _hasFound = true;
        }

        /// <summary>True once the tank volume and water surface are known; logs once if they are missing.</summary>
        private bool IsReady()
        {
            Find();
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
    }
}
