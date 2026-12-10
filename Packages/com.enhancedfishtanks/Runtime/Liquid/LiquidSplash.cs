using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// Cosmetic spray: droplets thrown up where the sloshing surface runs up a wall fast, and a crown of droplets
    /// when liquid that lifted off the floor lands again. Droplets fly under gravity and disappear when they fall back
    /// into the liquid (or far below the container). They leave the container only through its openings: a droplet
    /// that reaches the glass (a closed bottle's shoulder, a lid) stops there, and one that falls into another
    /// container's opening disappears into it. Viscous liquids barely splash.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Lives on a child of the container with a <see cref="ParticleSystem"/>, which it configures in <c>Awake</c>:
    /// world simulation space with gravity (droplets leave the container's motion behind once airborne), no automatic
    /// emission, stretched billboards so fast droplets read as streaks. Assign the droplet material on the renderer.
    /// </para>
    /// <para>
    /// Each frame eight points around the edge of the free surface (in its own frame, see
    /// <see cref="LiquidSlosh.SurfaceFrame"/>) are sampled; where the surface there rises faster than
    /// <see cref="LiquidEffectsMath.SprayRiseSpeed"/>, droplets are emitted at the rate
    /// <see cref="LiquidEffectsMath.SprayRate"/>, launched upwards at about the run-up speed, slightly inwards, plus
    /// the container's own velocity. Emission uses <see cref="ParticleSystem.Emit(ParticleSystem.EmitParams, int)"/>
    /// and a preallocated particle buffer: nothing is allocated per frame.
    /// </para>
    /// <para>
    /// Each droplet's last step is checked against its own container and the other containers nearby
    /// (<see cref="ContainerCrossing"/>): crossing a wall anywhere but an opening means it hit the glass and runs down
    /// it, so it is removed.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ParticleSystem))]
    public sealed class LiquidSplash : MonoBehaviour
    {
        // Points sampled around the edge of the free surface, and how close to the edge (fraction of the half-width).
        private const int EdgeSamples = 8;
        private const float EdgeFraction = 0.95f;

        // Longest a droplet may live (s), and how far below the container it may fall before it is dropped (m).
        private const float DropletLifetime = 2f;
        private const float FallLimit = 1f;

        // At most this many droplets per frame.
        private const int MaxEmitsPerFrame = 48;

        [Tooltip("Most droplets alive at once for this container.")]
        [SerializeField]
        private int _maxDroplets = 256;

        [Tooltip("Droplets per second, per edge point, per m/s of run-up above the spray speed.")]
        [SerializeField]
        private float _sprayDropletsPerMetre = 400f;

        [Tooltip("Droplets in the crown thrown up by a hard landing after lift-off (scaled down for gentler landings).")]
        [SerializeField]
        private float _landingDroplets = 40f;

        [Tooltip("Typical droplet radius (m).")]
        [SerializeField]
        private float _dropletRadius = 0.001f;

        [Tooltip("How much larger droplets are drawn than their physical size, so they read at demo distances.")]
        [SerializeField]
        private float _visualScale = 3f;

        [Tooltip("Seed for droplet directions and sizes. The same seed always gives the same spray.")]
        [SerializeField]
        private int _seed = 3;

        private ParticleSystem _system;
        private ParticleSystem.Particle[] _particles;
        private LiquidSlosh _slosh;
        private ITankVolume _volume;
        private ITankOpenings _openings;
        private Transform _container;
        private ContainerCrossing _crossing;
        private Vector3 _previousPosition;
        private Quaternion _previousRotation;
        private bool _hasPreviousPose;
        private ITankMotionSource _motion;
        private System.Random _random;
        private readonly float[] _previousRise = new float[EdgeSamples];
        private readonly float[] _pendingDroplets = new float[EdgeSamples];
        private bool _hasPreviousRise;
        private float _pendingLanding;
        private bool _hasLoggedMissing;

        /// <summary>Number of droplets in the air right now.</summary>
        public int DropletCount => _system != null ? _system.particleCount : 0;

        private void Awake()
        {
            _system = GetComponent<ParticleSystem>();
            _slosh = GetComponentInParent<LiquidSlosh>();
            _volume = GetComponentInParent<ITankVolume>();
            // Optional: droplets inherit the container's velocity when it is known.
            _motion = GetComponentInParent<ITankMotionSource>();
            if (_slosh == null || _volume == null)
            {
                if (!_hasLoggedMissing)
                {
                    Debug.LogError("LiquidSplash needs a LiquidSlosh and a tank volume on a parent; no spray.", this);
                    _hasLoggedMissing = true;
                }

                enabled = false;
                return;
            }

            // Optional: without known openings droplets are not stopped by the glass.
            _openings = GetComponentInParent<ITankOpenings>();
            _container = ((Component)_volume).transform;
            _crossing = new ContainerCrossing();
            _random = new System.Random(_seed);
            _particles = new ParticleSystem.Particle[_maxDroplets];
            ConfigureParticleSystem();
        }

        private void OnEnable()
        {
            if (_slosh != null)
            {
                _slosh.Landed += HandleLanded;
                _slosh.SloshReset += HandleReset;
            }
        }

        private void OnDisable()
        {
            if (_slosh != null)
            {
                _slosh.Landed -= HandleLanded;
                _slosh.SloshReset -= HandleReset;
            }
        }

        private void HandleLanded(LiquidSlosh slosh, float impactSpeed)
        {
            _pendingLanding += _landingDroplets * LiquidEffectsMath.LandingFoam(impactSpeed) *
                               LiquidEffectsMath.SplashViscosityFactor(_slosh.KinematicViscosity);
        }

        private void HandleReset(LiquidSlosh slosh)
        {
            // A teleport is not a wave: forget the previous edge heights, and the pose the walls moved from.
            _hasPreviousRise = false;
            _hasPreviousPose = false;
        }

        /// <summary>World-space simulation with gravity, manual emission only, stretched billboards.</summary>
        private void ConfigureParticleSystem()
        {
            ParticleSystem.MainModule main = _system.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.startLifetime = DropletLifetime;
            main.gravityModifier = 1f;
            main.maxParticles = _maxDroplets;
            main.loop = true;

            ParticleSystem.EmissionModule emission = _system.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = _system.shape;
            shape.enabled = false;

            var particleRenderer = GetComponent<ParticleSystemRenderer>();
            particleRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            particleRenderer.velocityScale = 0.03f;
            particleRenderer.lengthScale = 1f;

            if (!_system.isPlaying)
            {
                _system.Play();
            }
        }

        private void Update()
        {
            float deltaTime = Time.deltaTime;
            if (!(deltaTime > 0f))
            {
                return;
            }

            Vector4 frame = _slosh.SurfaceFrame;
            Vector4 centre = _slosh.SurfaceCentre;
            var axisX = new Vector3(frame.x, 0f, frame.y);
            var axisZ = new Vector3(-frame.y, 0f, frame.x);
            var surfaceCentre = new Vector3(centre.x, _slosh.SurfacePoint.y, centre.y);
            float viscosity = _slosh.KinematicViscosity;
            Vector3 containerVelocity = _motion != null ? _motion.LinearVelocity : Vector3.zero;
            Color color = DropletColor();

            for (int i = 0; i < EdgeSamples; i++)
            {
                float angle = 2f * Mathf.PI * i / EdgeSamples;
                Vector3 outward = axisX * Mathf.Cos(angle) + axisZ * Mathf.Sin(angle);
                Vector3 edgePoint = surfaceCentre +
                                    EdgeFraction * (axisX * (frame.z * Mathf.Cos(angle)) + axisZ * (frame.w * Mathf.Sin(angle)));
                float rise = _slosh.SurfaceHeightOffset(edgePoint);
                if (_hasPreviousRise)
                {
                    float riseSpeed = (rise - _previousRise[i]) / deltaTime;
                    _pendingDroplets[i] += LiquidEffectsMath.SprayRate(riseSpeed, _sprayDropletsPerMetre, viscosity) *
                                           deltaTime;
                    int due = Mathf.Min((int)_pendingDroplets[i], MaxEmitsPerFrame);
                    _pendingDroplets[i] -= due;
                    for (int d = 0; d < due; d++)
                    {
                        // Up at about the run-up speed, a little inwards (the sheet breaks over the liquid).
                        float up = riseSpeed * (0.8f + 0.8f * (float)_random.NextDouble());
                        Vector3 sideways = -outward * (0.05f + 0.2f * (float)_random.NextDouble()) +
                                           Vector3.Cross(Vector3.up, outward) * (0.15f * ((float)_random.NextDouble() - 0.5f));
                        Emit(edgePoint + Vector3.up * rise, Vector3.up * up + sideways + containerVelocity, color);
                    }
                }

                _previousRise[i] = rise;
            }

            _hasPreviousRise = true;
            EmitLandingCrown(surfaceCentre, axisX, axisZ, frame, containerVelocity, color);
        }

        /// <summary>A crown of droplets thrown up around the surface after a landing.</summary>
        private void EmitLandingCrown(Vector3 surfaceCentre, Vector3 axisX, Vector3 axisZ, Vector4 frame,
            Vector3 containerVelocity, Color color)
        {
            int due = Mathf.Min((int)_pendingLanding, MaxEmitsPerFrame);
            _pendingLanding -= due;
            for (int d = 0; d < due; d++)
            {
                float angle = 2f * Mathf.PI * (float)_random.NextDouble();
                float reach = 0.5f + 0.45f * (float)_random.NextDouble();
                Vector3 outward = axisX * Mathf.Cos(angle) + axisZ * Mathf.Sin(angle);
                Vector3 point = surfaceCentre + reach * (axisX * (frame.z * Mathf.Cos(angle)) + axisZ * (frame.w * Mathf.Sin(angle)));
                float up = 0.4f + 0.8f * (float)_random.NextDouble();
                Vector3 velocity = Vector3.up * up + outward * (0.1f + 0.2f * (float)_random.NextDouble()) + containerVelocity;
                Emit(point + Vector3.up * _slosh.SurfaceHeightOffset(point), velocity, color);
            }
        }

        private void LateUpdate()
        {
            int count = _system.GetParticles(_particles);
            if (count == 0)
            {
                RememberPose();
                return;
            }

            float lowest = _slosh.BottomPoint.y - FallLimit;
            float surfaceHeight = _slosh.SurfacePoint.y;
            float deltaTime = Mathf.Max(Time.deltaTime, 1e-4f);
            FindOtherContainers(count);
            Quaternion toLocal = Quaternion.Inverse(_container.rotation);
            // The step's start in the pose the walls had then: a shoved container's wall sweeps into the droplets.
            Vector3 previousPosition = _hasPreviousPose ? _previousPosition : _container.position;
            Quaternion toPreviousLocal = Quaternion.Inverse(_hasPreviousPose ? _previousRotation : _container.rotation);
            for (int i = 0; i < count; i++)
            {
                ParticleSystem.Particle particle = _particles[i];
                Vector3 position = particle.position;
                Vector3 before = position - particle.velocity * deltaTime;
                Vector3 localNow = toLocal * (position - _container.position);
                bool falling = particle.velocity.y < 0f;
                bool inside = ContainerCrossing.IsInside(_volume, _container, localNow);
                bool inLiquid = position.y < surfaceHeight + _slosh.SurfaceHeightOffset(position);
                bool hitGlass = _openings != null &&
                                ContainerCrossing.CrossLocal(_openings, _volume, toPreviousLocal * (before - previousPosition),
                                    localNow) == CrossingKind.HitGlass;
                if ((falling && inside && inLiquid) || position.y < lowest || hitGlass || IntoOtherContainer(before, position))
                {
                    // Back in the liquid, on the glass, in another container, or long gone: remove it.
                    particle.remainingLifetime = 0f;
                    _particles[i] = particle;
                }
            }

            _system.SetParticles(_particles, count);
            RememberPose();
        }

        private void RememberPose()
        {
            _previousPosition = _container.position;
            _previousRotation = _container.rotation;
            _hasPreviousPose = true;
        }

        /// <summary>Finds the other containers near the droplets (their bounds, grown a little).</summary>
        private void FindOtherContainers(int count)
        {
            Vector3 min = _particles[0].position;
            Vector3 max = min;
            for (int i = 1; i < count; i++)
            {
                min = Vector3.Min(min, _particles[i].position);
                max = Vector3.Max(max, _particles[i].position);
            }

            _crossing.FindNear(min, max, _slosh);
        }

        /// <summary>True if the step fell into another container's opening or hit its glass.</summary>
        private bool IntoOtherContainer(Vector3 before, Vector3 now)
        {
            for (int r = 0; r < _crossing.Count; r++)
            {
                CrossingKind kind = _crossing.Cross(r, before, now);
                if (kind == CrossingKind.EnteredThroughOpening || kind == CrossingKind.HitGlass)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The liquid's colour, well lightened (a thin droplet absorbs little and catches the light), mostly opaque.
        /// </summary>
        private Color DropletColor()
        {
            LiquidPreset preset = _slosh.Preset;
            Color water = preset != null ? preset.WaterColor : new Color(0.08f, 0.42f, 0.48f, 1f);
            Color color = Color.Lerp(new Color(water.r, water.g, water.b, 1f), Color.white, 0.6f);
            color.a = 0.85f;
            return color;
        }

        private void Emit(Vector3 worldPoint, Vector3 velocity, Color color)
        {
            // Sizes vary ±50 % around the typical radius; drawn larger by the visual scale.
            float size = 2f * _dropletRadius * (0.5f + (float)_random.NextDouble()) * _visualScale;
            var emitParams = new ParticleSystem.EmitParams
            {
                position = worldPoint,
                velocity = velocity,
                startSize = size,
                startLifetime = DropletLifetime,
                startColor = color,
                applyShapeToPosition = false
            };
            _system.Emit(emitParams, 1);
        }

        private void OnValidate()
        {
            // At least a handful to be visible; beyond 1024 per container the per-frame checks get costly.
            _maxDroplets = Mathf.Clamp(_maxDroplets, 16, 1024);
            // Rates are non-negative; beyond these the cap is reached within a frame or two.
            _sprayDropletsPerMetre = Mathf.Clamp(_sprayDropletsPerMetre, 0f, 5000f);
            _landingDroplets = Mathf.Clamp(_landingDroplets, 0f, 500f);
            // 0.2 mm droplets are mist; 5 mm ones would be blobs, not spray.
            _dropletRadius = Mathf.Clamp(_dropletRadius, 0.0002f, 0.005f);
            // 1 = true size; beyond 10 droplets would look like marbles.
            _visualScale = Mathf.Clamp(_visualScale, 1f, 10f);
        }
    }
}
