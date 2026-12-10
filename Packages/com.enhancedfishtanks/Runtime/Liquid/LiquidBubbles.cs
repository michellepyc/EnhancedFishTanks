using System;
using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// Cosmetic bubbles inside the liquid: a soda's steady fizz, air whipped in by hard shaking, and a burst when
    /// liquid that lifted off the floor lands again. Bubbles rise at their Stokes speed for the liquid's viscosity
    /// (fast in water, hanging in honey) and pop at the surface.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Lives on a child of the container with a <see cref="ParticleSystem"/>, which it configures in
    /// <c>Awake</c>: local simulation space (bubbles move with the container), no automatic emission or shape, a
    /// fade in and out over the bubble's lifetime. Assign the particle material (a small soft ring, rendered after the
    /// liquid and before the glass) on the particle renderer.
    /// </para>
    /// <para>
    /// Every frame <c>Update</c> emits the due number of bubbles at random points inside the liquid (below the
    /// sloshing surface; steady fizz prefers the lower half, as real carbonation nucleates on the floor and walls),
    /// and <c>LateUpdate</c> steers every live bubble straight up in world space at
    /// <see cref="LiquidEffectsMath.BubbleRiseSpeed"/> with a slight wobble, removing bubbles that reach the surface,
    /// leave the container or end up in the air gap under floating liquid. Emission uses
    /// <see cref="ParticleSystem.Emit(ParticleSystem.EmitParams, int)"/> and a preallocated particle buffer, so nothing
    /// is allocated per frame.
    /// </para>
    /// <para>
    /// A fizzy liquid's steady fizz rises in streams from a few fixed nucleation sites near the floor (as carbonation
    /// does from scratches and dust on the glass), and a handful of bubbles cling to the inner wall below the surface
    /// until sloshing uncovers them. Bubbles that pop at the surface are reported through
    /// <see cref="BubblesPopped"/>, so the foam can grow from them.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ParticleSystem))]
    public sealed class LiquidBubbles : MonoBehaviour
    {
        // Longest a bubble may live (s); in water it reaches the surface long before, in honey it fades out.
        private const float BubbleLifetime = 12f;

        // At most this many bubbles are emitted in one frame; the rest wait for the next frames.
        private const int MaxEmitsPerFrame = 64;

        // Random points tried per bubble before giving up on it for this frame.
        private const int SpawnAttempts = 4;

        // Bubble radius without a preset (m).
        private const float DefaultBubbleRadius = 0.0006f;

        // Nucleation sites for the fizz: how many, how close to the floor (fraction of the container height) they are
        // picked, and how far (m) a bubble may start from its site.
        private const int NucleationSiteCount = 6;
        private const float SiteBand = 0.25f;
        private const float SiteJitter = 0.002f;

        // Bubbles clinging to the glass are marked by this much longer lifetime (s); they do not rise.
        private const float ClingingLifetime = 600f;

        // Sideways wobble as a fraction of the rise speed, and its rate (rad/s).
        private const float WobbleFraction = 0.15f;
        private const float WobbleRate = 9f;

        [Tooltip("Most bubbles alive at once in this container.")]
        [SerializeField]
        private int _maxBubbles = 256;

        [Tooltip("Bubbles per second whipped in at full agitation (scale with the container's size).")]
        [SerializeField]
        private float _shakeBubbleRate = 80f;

        [Tooltip("Bubbles released by a hard landing after lift-off (scaled down for gentler landings).")]
        [SerializeField]
        private float _landingBubbles = 40f;

        [Tooltip("How much larger bubbles are drawn than their physical size (sub-millimetre bubbles would be under a " +
                 "pixel at demo distances). The rise speed always uses the physical radius.")]
        [SerializeField]
        private float _visualScale = 4f;

        [Tooltip("Bubbles clinging to the inner wall of a fizzy liquid (0 for none).")]
        [SerializeField]
        private int _clingingBubbles = 12;

        [Tooltip("Seed for bubble placement and size. The same seed always gives the same bubbles.")]
        [SerializeField]
        private int _seed = 1;

        private ParticleSystem _system;
        private ParticleSystem.Particle[] _particles;
        private LiquidSlosh _slosh;
        private ITankVolume _volume;
        private ITankMotionSource _motion;
        private System.Random _random;
        private float _pendingBubbles;
        private bool _hasLoggedMissing;
        private readonly Vector3[] _sites = new Vector3[NucleationSiteCount];
        private int _clingingAlive;

        /// <summary>Number of bubbles alive right now.</summary>
        public int BubbleCount => _system != null ? _system.particleCount : 0;

        /// <summary>Number of bubbles clinging to the glass right now.</summary>
        public int ClingingCount => _clingingAlive;

        /// <summary>Number of nucleation sites the fizz rises from.</summary>
        public int SiteCount => NucleationSiteCount;

        /// <summary>World position of nucleation site <paramref name="index"/>.</summary>
        public Vector3 SiteWorldPosition(int index)
        {
            return transform.TransformPoint(_sites[index]);
        }

        /// <summary>Raised after bubbles pop at the surface, with how many popped this frame.</summary>
        public event Action<LiquidBubbles, int> BubblesPopped;

        private void Awake()
        {
            _system = GetComponent<ParticleSystem>();
            _slosh = GetComponentInParent<LiquidSlosh>();
            _volume = GetComponentInParent<ITankVolume>();
            // Optional: without it only the steady fizz and landings make bubbles.
            _motion = GetComponentInParent<ITankMotionSource>();
            if (_slosh == null || _volume == null)
            {
                if (!_hasLoggedMissing)
                {
                    Debug.LogError("LiquidBubbles needs a LiquidSlosh and a tank volume on a parent; no bubbles.", this);
                    _hasLoggedMissing = true;
                }

                enabled = false;
                return;
            }

            _random = new System.Random(_seed);
            _particles = new ParticleSystem.Particle[_maxBubbles];
            ConfigureParticleSystem();
            ChooseNucleationSites();
        }

        private void OnEnable()
        {
            if (_slosh != null)
            {
                _slosh.Landed += HandleLanded;
            }
        }

        private void OnDisable()
        {
            if (_slosh != null)
            {
                _slosh.Landed -= HandleLanded;
            }
        }

        private void HandleLanded(LiquidSlosh slosh, float impactSpeed)
        {
            _pendingBubbles += _landingBubbles * LiquidEffectsMath.LandingFoam(impactSpeed);
        }

        /// <summary>
        /// Local simulation (bubbles ride along with the container), manual emission only, and a short fade at both
        /// ends of a bubble's life. The renderer and its material stay as authored.
        /// </summary>
        private void ConfigureParticleSystem()
        {
            ParticleSystem.MainModule main = _system.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.startSpeed = 0f;
            main.startLifetime = BubbleLifetime;
            main.gravityModifier = 0f;
            main.maxParticles = _maxBubbles;
            main.loop = true;

            ParticleSystem.EmissionModule emission = _system.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = _system.shape;
            shape.enabled = false;

            // Fade in over the first 0.05 s (bubbles in water live well under a second) and out over the last 20 %
            // (bubbles that never reach the surface, as in honey).
            float fadeIn = 0.05f / BubbleLifetime;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[]
                {
                    new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, fadeIn), new GradientAlphaKey(1f, 0.8f),
                    new GradientAlphaKey(0f, 1f)
                });
            ParticleSystem.ColorOverLifetimeModule fade = _system.colorOverLifetime;
            fade.enabled = true;
            fade.color = new ParticleSystem.MinMaxGradient(gradient);

            if (!_system.isPlaying)
            {
                _system.Play();
            }
        }

        /// <summary>
        /// Picks the fizz's nucleation sites once (seeded): random points inside the container within the lowest
        /// quarter of its height, moved down to just above the floor. Kept in this object's local space, so they move
        /// with the container.
        /// </summary>
        private void ChooseNucleationSites()
        {
            Bounds bounds = _volume.LocalBounds;
            float band = bounds.min.y + SiteBand * bounds.size.y;
            for (int i = 0; i < NucleationSiteCount; i++)
            {
                Vector3 local = Vector3.zero;
                // A bounded number of tries; the last point drawn is used even if it is higher up.
                for (int attempt = 0; attempt < 16; attempt++)
                {
                    local = transform.InverseTransformPoint(_volume.RandomPointInside(0.005f, _random));
                    if (local.y < band)
                    {
                        break;
                    }
                }

                local.y = bounds.min.y + 0.004f;
                _sites[i] = local;
            }
        }

        private void Update()
        {
            float deltaTime = Time.deltaTime;
            if (!(deltaTime > 0f))
            {
                return;
            }

            LiquidPreset preset = _slosh.Preset;
            float fizzRate = preset != null ? preset.FizzRate : 0f;
            float radius = preset != null ? preset.BubbleRadius : DefaultBubbleRadius;
            float level = _motion != null ? LiquidEffectsMath.AgitationLevel(_motion.Agitation) : 0f;
            float rate = LiquidEffectsMath.BubbleRate(fizzRate, _shakeBubbleRate, level);

            // Keep the backlog bounded, so a long stall does not release a flood of bubbles at once.
            _pendingBubbles = Mathf.Min(_pendingBubbles + rate * deltaTime, 4f * MaxEmitsPerFrame);
            int due = Mathf.Min((int)_pendingBubbles, MaxEmitsPerFrame);
            _pendingBubbles -= due;

            // The fizz's share of the bubbles rises from the nucleation sites (or, if a site is out of the liquid, from
            // the lower half of it); shaken-in air starts anywhere.
            float fizzShare = rate > 0f ? fizzRate / rate : 0f;
            for (int i = 0; i < due; i++)
            {
                bool fizz = _random.NextDouble() < fizzShare;
                if ((fizz && TryNucleationPoint(radius, out Vector3 worldPoint)) ||
                    TryFindSpawnPoint(radius, fizz, out worldPoint))
                {
                    Emit(worldPoint, radius, BubbleLifetime);
                }
            }

            // A fizzy liquid keeps a few bubbles clinging to the glass, replaced one per frame when lost.
            if (fizzRate > 0f && _clingingAlive < _clingingBubbles && TryFindWallPoint(radius, out Vector3 wallPoint))
            {
                Emit(wallPoint, radius, ClingingLifetime);
                _clingingAlive++;
            }
        }

        /// <summary>A start point at a random nucleation site, jittered a little; false if the site is out of the liquid.</summary>
        private bool TryNucleationPoint(float radius, out Vector3 worldPoint)
        {
            Vector3 site = _sites[_random.Next(NucleationSiteCount)];
            var jitter = new Vector3(((float)_random.NextDouble() - 0.5f) * 2f * SiteJitter, 0f,
                ((float)_random.NextDouble() - 0.5f) * 2f * SiteJitter);
            worldPoint = transform.TransformPoint(site + jitter);
            bool submerged = -HeightAboveSurface(worldPoint) > 2f * radius;
            bool aboveGap = _slosh.LiftGap <= 0f || worldPoint.y > _slosh.BottomPoint.y + 2f * radius;
            return submerged && aboveGap && _volume.SignedDistanceToWall(worldPoint, out _) > radius;
        }

        /// <summary>A point just inside the glass, under the surface, for a clinging bubble; false if none found.</summary>
        private bool TryFindWallPoint(float radius, out Vector3 worldPoint)
        {
            Vector3 inner = _volume.RandomPointInside(2f * radius, _random);
            float distance = _volume.SignedDistanceToWall(inner, out Vector3 inwardNormal);
            worldPoint = inner - inwardNormal * (distance - radius);
            return -HeightAboveSurface(worldPoint) > 4f * radius;
        }

        private void LateUpdate()
        {
            int count = _system.GetParticles(_particles);
            if (count == 0)
            {
                return;
            }

            float viscosity = _slosh.KinematicViscosity;
            Vector3 upLocal = transform.InverseTransformDirection(Vector3.up);
            int popped = 0;
            int clinging = 0;
            bool floating = _slosh.LiftGap > 0f;
            float bottomHeight = _slosh.BottomPoint.y;
            float time = Time.time;

            for (int i = 0; i < count; i++)
            {
                ParticleSystem.Particle particle = _particles[i];
                Vector3 worldPoint = transform.TransformPoint(particle.position);
                // The drawn size is the physical diameter times the visual scale.
                float radius = 0.5f * particle.startSize / _visualScale;

                bool inside = _volume.SignedDistanceToWall(worldPoint, out _) > -radius;
                bool belowSurface = HeightAboveSurface(worldPoint) < 0f;
                bool aboveGap = !floating || worldPoint.y > bottomHeight;
                bool isClinging = particle.startLifetime > BubbleLifetime + 1f;
                if (!inside || !belowSurface || !aboveGap)
                {
                    // Popped at the surface, or carried out of the liquid: remove it.
                    particle.remainingLifetime = 0f;
                    if (inside && !belowSurface)
                    {
                        popped++;
                    }
                }
                else if (isClinging)
                {
                    // Stuck to the glass: rides along with the container.
                    particle.velocity = Vector3.zero;
                    clinging++;
                }
                else
                {
                    float riseSpeed = LiquidEffectsMath.BubbleRiseSpeed(radius, viscosity);
                    float phase = (particle.randomSeed % 1000u) * 0.0063f + WobbleRate * time;
                    Vector3 wobble = transform.InverseTransformDirection(
                        new Vector3(Mathf.Sin(phase), 0f, Mathf.Cos(0.7f * phase)));
                    particle.velocity = (upLocal + WobbleFraction * wobble) * riseSpeed;
                }

                _particles[i] = particle;
            }

            _system.SetParticles(_particles, count);
            _clingingAlive = clinging;
            if (popped > 0)
            {
                BubblesPopped?.Invoke(this, popped);
            }
        }

        /// <summary>
        /// A random world point inside the liquid, clear of the walls and the surface by two bubble radii (and in the
        /// lower half of the liquid when <paramref name="deep"/>). False if none of a few tries qualifies.
        /// </summary>
        private bool TryFindSpawnPoint(float radius, bool deep, out Vector3 worldPoint)
        {
            float margin = 2f * radius;
            float minimumDepth = deep ? Mathf.Max(margin, 0.5f * _slosh.FillDepth) : margin;
            bool floating = _slosh.LiftGap > 0f;
            float bottomHeight = _slosh.BottomPoint.y;
            for (int attempt = 0; attempt < SpawnAttempts; attempt++)
            {
                worldPoint = _volume.RandomPointInside(margin, _random);
                bool deepEnough = -HeightAboveSurface(worldPoint) > minimumDepth;
                bool aboveGap = !floating || worldPoint.y > bottomHeight + margin;
                if (deepEnough && aboveGap)
                {
                    return true;
                }
            }

            worldPoint = default;
            return false;
        }

        private void Emit(Vector3 worldPoint, float radius, float lifetime)
        {
            // Sizes vary ±40 % around the preset radius; drawn larger by the visual scale.
            float size = 2f * radius * (0.6f + 0.8f * (float)_random.NextDouble()) * _visualScale;
            var emitParams = new ParticleSystem.EmitParams
            {
                position = transform.InverseTransformPoint(worldPoint),
                velocity = Vector3.zero,
                startSize = size,
                startLifetime = lifetime,
                startColor = Color.white,
                applyShapeToPosition = false
            };
            _system.Emit(emitParams, 1);
        }

        /// <summary>
        /// Height (m) of a world point above the sloshing surface: positive in the air. The surface is the level rest
        /// plane through <see cref="LiquidSlosh.SurfacePoint"/> plus <see cref="LiquidSlosh.SurfaceHeightOffset"/>.
        /// </summary>
        private float HeightAboveSurface(Vector3 worldPoint)
        {
            return worldPoint.y - _slosh.SurfacePoint.y - _slosh.SurfaceHeightOffset(worldPoint);
        }

        private void OnValidate()
        {
            // At least a handful to be visible; beyond 1024 per container the per-frame steering gets costly.
            _maxBubbles = Mathf.Clamp(_maxBubbles, 16, 1024);
            // Rates are non-negative; above 1000/s the particle cap is reached almost at once.
            _shakeBubbleRate = Mathf.Clamp(_shakeBubbleRate, 0f, 1000f);
            _landingBubbles = Mathf.Clamp(_landingBubbles, 0f, 500f);
            // A handful at most; they are a detail, not a coating.
            _clingingBubbles = Mathf.Clamp(_clingingBubbles, 0, 64);
            // 1 = true size; beyond 10 bubbles would look like marbles.
            _visualScale = Mathf.Clamp(_visualScale, 1f, 10f);
        }
    }
}
