using System.Collections.Generic;
using EnhancedFishtanks.Input;
using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// Pouring: when the liquid's surface rises above the lowest edge of one of the container's openings (a tilted
    /// cup, a bottle turned over, a tank with an open side), liquid leaves through it as a falling stream and the
    /// container loses that volume. A stream that falls into another container's opening fills that container;
    /// anything else ends on the floor and is gone (there is no refill).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Lives on a child of the container with a <see cref="ParticleSystem"/>, which it configures in <c>Awake</c>
    /// (world space, gravity, manual emission, stretched billboards; assign the droplet material on the renderer).
    /// The container needs an <see cref="ITankOpenings"/> (both built-in tank volumes are) and a
    /// <see cref="LiquidSlosh"/>.
    /// </para>
    /// <para>
    /// Each frame, for each opening, the head h is the height of the sloshing surface above the opening's lowest edge
    /// point (<see cref="OpeningMath.LowestEdgePoint"/>). With h &gt; 0 liquid leaves over the edge at the weir rate
    /// <see cref="OpeningMath.WeirFlow"/>, or, once the whole opening is under the surface, at the orifice rate
    /// <see cref="OpeningMath.OrificeFlow"/> (halved: air has to bubble in through the same opening, the "glug" of a
    /// bottle), never faster than the whole opening passing liquid at √(2gh), and slower for viscous liquids
    /// (<see cref="OpeningMath.ViscousPourFactor"/>). Waves spill over the rim in bursts, because the head includes
    /// the slosh.
    /// </para>
    /// <para>
    /// The removed volume is carried by the stream particles (in their custom data), so it is conserved: in the air,
    /// delivered to a receiving container, or lost on the floor. Receivers are found with one
    /// <see cref="Physics.OverlapBoxNonAlloc(Vector3, Vector3, Collider[], Quaternion, int, QueryTriggerInteraction)"/>
    /// per frame on the <see cref="TankDragController.PickLayerName"/> layer (every container's trigger pick proxy);
    /// a particle whose last step crossed one of a receiver's openings inwards
    /// (<see cref="OpeningMath.CrossesOpening"/>) is added to it with <see cref="LiquidSlosh.AddLiquid"/>, and one
    /// that reaches a receiver's inside any other way has hit its glass and runs off. Nothing is allocated per frame.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ParticleSystem))]
    public sealed class LiquidPour : MonoBehaviour
    {
        // The stream's particles live at most this long (s); the floor normally ends them sooner.
        private const float StreamLifetime = 3f;

        // How far below the container's bottom the stream falls when no floor is assigned (m).
        private const float FallLimit = 1f;

        // Remaining lifetime given to particles that are ended (s): shorter than any frame.
        private const float EndingLifetime = 1e-5f;

        // Heads below this (m) do not pour: a film too thin to break over the rim.
        private const float MinimumHead = 2e-4f;

        // Air must enter through a submerged opening while liquid leaves it: about half the free orifice flow
        // (APPROXIMATE; a glugging bottle empties at roughly half the rate of a vented one).
        private const float SubmergedAirFactor = 0.5f;

        // Fraction of √(2gh) the liquid has as it leaves the edge (a weir's nappe leaves at about the critical speed).
        private const float ExitSpeedFactor = 0.6f;

        // Liquid running over a full container's rim leaves with this head (m): a thin film, slowly.
        private const float OverflowHead = 0.002f;

        // Speed (m/s) of the film running over a brim-full rim, and the thickest such film drawn (m).
        private const float OverflowSpeed = 0.2f;
        private const float MaximumRunOverWidth = 0.006f;

        // Narrowest stream drawn (m): thinner trickles are drawn this wide so they stay visible.
        private const float MinimumStreamWidth = 0.002f;

        // The stream starts just outside the rim so it clears the glass (m).
        private const float RimClearance = 0.004f;

        // Receivers checked per frame, and stream particles emitted per opening per frame at most.
        private const int MaxReceivers = 8;
        private const int MaxEmitsPerFrame = 24;

        [Tooltip("Most stream particles alive at once.")]
        [SerializeField]
        private int _maxParticles = 512;

        [Tooltip("Stream particles emitted per second while pouring (more gives a smoother stream).")]
        [SerializeField]
        private float _particlesPerSecond = 600f;

        [Tooltip("Optional: the top of this transform is the floor (e.g. the table top) where the stream ends. " +
                 "Without one the stream falls 1 m below the container.")]
        [SerializeField]
        private Transform _floor;

        [Tooltip("How much wider the stream is drawn than its physical width (1 = true width).")]
        [SerializeField]
        private float _visualScale = 1f;

        [Tooltip("Seed for the stream's spread. The same seed always gives the same stream.")]
        [SerializeField]
        private int _seed = 5;

        private ParticleSystem _system;
        private ParticleSystem.Particle[] _particles;
        private List<Vector4> _volumes;
        private readonly Collider[] _overlaps = new Collider[MaxReceivers];
        private readonly LiquidSlosh[] _receivers = new LiquidSlosh[MaxReceivers];
        private readonly ITankOpenings[] _receiverOpenings = new ITankOpenings[MaxReceivers];
        private readonly ITankVolume[] _receiverVolumes = new ITankVolume[MaxReceivers];
        private readonly LiquidPour[] _receiverPours = new LiquidPour[MaxReceivers];
        private LiquidSlosh _slosh;
        private ITankOpenings _openings;
        private ITankMotionSource _motion;
        private Transform _container;
        private System.Random _random;
        private int _pickMask;
        private float _unassignedVolume;
        private float _overflowVolume;
        private float _pendingParticles;
        private bool _hasLoggedMissing;

        /// <summary>Total volume (m³) that has left the container through its openings.</summary>
        public float PouredVolume { get; private set; }

        /// <summary>
        /// Total volume (m³) of this container's stream that went into other containers (including any they could not
        /// hold and spilled over their own rims).
        /// </summary>
        public float DeliveredVolume { get; private set; }

        /// <summary>Total volume (m³) of this container's stream that ended on the floor or hit glass.</summary>
        public float LostVolume { get; private set; }

        /// <summary>Volume (m³) of the stream in the air right now.</summary>
        public float AirborneVolume { get; private set; }

        /// <summary>True while liquid is leaving through an opening this frame.</summary>
        public bool IsPouring { get; private set; }

        /// <summary>Number of stream particles in the air right now.</summary>
        public int ParticleCount => _system != null ? _system.particleCount : 0;

        private void Awake()
        {
            _system = GetComponent<ParticleSystem>();
            _slosh = GetComponentInParent<LiquidSlosh>();
            _openings = GetComponentInParent<ITankOpenings>();
            // Optional: the stream inherits the container's motion when it is known.
            _motion = GetComponentInParent<ITankMotionSource>();
            if (_slosh == null || _openings == null)
            {
                if (!_hasLoggedMissing)
                {
                    Debug.LogError("LiquidPour needs a LiquidSlosh and a tank volume with openings on a parent; no pouring.",
                        this);
                    _hasLoggedMissing = true;
                }

                enabled = false;
                return;
            }

            _container = ((Component)_openings).transform;
            _random = new System.Random(_seed);
            _particles = new ParticleSystem.Particle[_maxParticles];
            _volumes = new List<Vector4>(_maxParticles);
            _pickMask = LayerMask.GetMask(TankDragController.PickLayerName);
            ConfigureParticleSystem();
        }

        /// <summary>World-space simulation with gravity, manual emission, stretched billboards.</summary>
        private void ConfigureParticleSystem()
        {
            ParticleSystem.MainModule main = _system.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.startLifetime = StreamLifetime;
            main.gravityModifier = 1f;
            main.maxParticles = _maxParticles;
            main.loop = true;

            ParticleSystem.EmissionModule emission = _system.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = _system.shape;
            shape.enabled = false;
            // The carried volume lives in Custom1, written only from script: an enabled Custom Data module would
            // overwrite it from its curves at every simulation step.
            ParticleSystem.CustomDataModule customData = _system.customData;
            customData.enabled = false;

            var particleRenderer = GetComponent<ParticleSystemRenderer>();
            particleRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            // Each particle stretched over about one frame of its travel, so the column reads as continuous.
            particleRenderer.velocityScale = 0.015f;
            particleRenderer.lengthScale = 1f;

            if (!_system.isPlaying)
            {
                _system.Play();
            }
        }

        /// <summary>
        /// Liquid poured into this container beyond full (m³): it spills over the lowest point of the rim this frame
        /// (anywhere around a level rim), counted in <see cref="PouredVolume"/>.
        /// </summary>
        public void AcceptOverflow(float volume)
        {
            if (volume > 0f)
            {
                _overflowVolume += volume;
            }
        }

        private void Update()
        {
            float deltaTime = Time.deltaTime;
            IsPouring = false;
            if (!(deltaTime > 0f))
            {
                return;
            }

            Quaternion rotation = _container.rotation;
            Vector3 upLocal = Quaternion.Inverse(rotation) * Vector3.up;
            SpillOverflow(rotation, upLocal, deltaTime);
            if (_slosh.LiquidVolume <= 0f)
            {
                return;
            }

            float surfaceHeight = _slosh.SurfacePoint.y;
            float flowFactor = OpeningMath.ViscousPourFactor(_slosh.KinematicViscosity);
            Vector4 frame = _slosh.SurfaceFrame;
            // The volume between the surface and an edge h below it is about h times the surface area; never take
            // more than that in one step, so a big opening cannot overshoot the edge.
            float surfaceArea = Mathf.PI * frame.z * frame.w;

            for (int i = 0; i < _openings.OpeningCount; i++)
            {
                ContainerOpening opening = _openings.GetOpening(i);
                Vector3 lipLocal = OpeningMath.LowestEdgePoint(opening, upLocal);
                Vector3 lip = _container.TransformPoint(lipLocal);
                float head = surfaceHeight + _slosh.SurfaceHeightOffset(lip) - lip.y;
                if (head <= MinimumHead)
                {
                    continue;
                }

                float flow = Flow(opening, upLocal, head, surfaceHeight) * flowFactor;
                float removed = _slosh.RemoveLiquid(Mathf.Min(flow * deltaTime, head * surfaceArea));
                if (removed <= 0f)
                {
                    continue;
                }

                IsPouring = true;
                PouredVolume += removed;
                EmitStream(opening, lipLocal, head, flow, removed, rotation, deltaTime);
            }
        }

        /// <summary>Emits the overflow received since the last frame over the first opening's lowest edge.</summary>
        private void SpillOverflow(Quaternion rotation, Vector3 upLocal, float deltaTime)
        {
            if (_overflowVolume <= 0f || _openings.OpeningCount == 0)
            {
                return;
            }

            ContainerOpening opening = _openings.GetOpening(0);
            IsPouring = true;
            PouredVolume += _overflowVolume;
            float flow = _overflowVolume / deltaTime;
            bool level = Mathf.Abs(Vector3.Dot(upLocal, opening.AxisU)) < 1e-3f &&
                         Mathf.Abs(Vector3.Dot(upLocal, opening.AxisV)) < 1e-3f;
            if (level)
            {
                EmitRunOver(opening, flow, _overflowVolume, rotation, deltaTime);
            }
            else
            {
                EmitStream(opening, OpeningMath.LowestEdgePoint(opening, upLocal), OverflowHead, flow, _overflowVolume,
                    rotation, deltaTime);
            }

            _overflowVolume = 0f;
        }

        /// <summary>
        /// A level rim has no lowest point: a brim-full container runs over all around it, as a thin film of
        /// thickness Q / (perimeter · v). Each particle leaves from a random point of the rim, slowly outwards.
        /// </summary>
        private void EmitRunOver(in ContainerOpening opening, float flow, float volume, Quaternion rotation,
            float deltaTime)
        {
            float film = flow / (OpeningMath.Perimeter(opening) * OverflowSpeed);
            float size = Mathf.Clamp(film, MinimumStreamWidth, MaximumRunOverWidth) * _visualScale;
            Color color = StreamColor();
            int due = DueParticles(deltaTime);
            _unassignedVolume += volume;
            for (int p = 0; p < due; p++)
            {
                Vector3 rimLocal = OpeningMath.RimPoint(opening, (float)_random.NextDouble());
                Vector3 radial = rotation * (rimLocal - opening.Centre);
                radial = radial.sqrMagnitude > 1e-10f ? radial.normalized : rotation * opening.AxisU;
                var emitParams = new ParticleSystem.EmitParams
                {
                    position = _container.TransformPoint(rimLocal) + radial * RimClearance,
                    velocity = radial * OverflowSpeed,
                    startSize = size,
                    startLifetime = StreamLifetime,
                    startColor = color,
                    applyShapeToPosition = false
                };
                _system.Emit(emitParams, 1);
            }
        }

        /// <summary>Stream particles due this frame at the configured rate (at least one, at most the per-frame cap).</summary>
        private int DueParticles(float deltaTime)
        {
            _pendingParticles += _particlesPerSecond * deltaTime;
            int due = Mathf.Clamp((int)_pendingParticles, 1, MaxEmitsPerFrame);
            _pendingParticles = Mathf.Max(_pendingParticles - due, 0f);
            return due;
        }

        /// <summary>Flow (m³/s) through one opening with the given head, before the viscosity factor.</summary>
        private float Flow(in ContainerOpening opening, Vector3 upLocal, float head, float surfaceHeight)
        {
            float area = opening.Area;
            // The whole opening passing liquid at √(2gh) is the most any edge can deliver.
            float limit = OpeningMath.OrificeFlow(area, head);
            Vector3 highest = _container.TransformPoint(OpeningMath.LowestEdgePoint(opening, -upLocal));
            if (surfaceHeight + _slosh.SurfaceHeightOffset(highest) > highest.y)
            {
                // Entirely under the surface: an orifice at the depth of its centre, with air bubbling back in.
                float depth = surfaceHeight - _container.TransformPoint(opening.Centre).y;
                return SubmergedAirFactor * Mathf.Min(OpeningMath.OrificeFlow(area, depth), limit);
            }

            return Mathf.Min(OpeningMath.WeirFlow(head, OpeningMath.SpillWidth(opening, upLocal, head)), limit);
        }

        /// <summary>
        /// Emits this frame's stream particles at the lip: spread across the spilling width, leaving outwards over the
        /// edge at a fraction of √(2gh) plus the container's own velocity, drawn as wide as the stream.
        /// </summary>
        private void EmitStream(in ContainerOpening opening, Vector3 lipLocal, float head, float flow, float removed,
            Quaternion rotation, float deltaTime)
        {
            Vector3 lip = _container.TransformPoint(lipLocal);
            // Outward over the edge: from the opening's centre to the lip, within the opening's plane, tipped out.
            Vector3 radial = rotation * (lipLocal - opening.Centre);
            radial = radial.sqrMagnitude > 1e-10f ? radial.normalized : rotation * opening.AxisU;
            Vector3 normal = rotation * opening.Normal;
            Vector3 across = Vector3.Cross(normal, radial);
            Vector3 outward = (radial + 0.5f * normal).normalized;
            float speed = ExitSpeedFactor * Mathf.Sqrt(2f * SloshMath.Gravity * head);
            Vector3 containerVelocity = _motion != null
                ? _motion.LinearVelocity + Vector3.Cross(_motion.AngularVelocity, lip - _container.position)
                : Vector3.zero;

            // Width of the sheet over the edge; the particles are drawn as wide as a round jet carrying this flow at
            // this speed, d = 2√(Q / (π v)), never wider than the sheet.
            float width = OpeningMath.SpillWidth(opening, Quaternion.Inverse(rotation) * Vector3.up, head);
            float jet = 2f * Mathf.Sqrt(flow / (Mathf.PI * Mathf.Max(speed, 0.05f)));
            float size = Mathf.Clamp(jet, MinimumStreamWidth, Mathf.Max(width, MinimumStreamWidth)) * _visualScale;
            Color color = StreamColor();

            int due = DueParticles(deltaTime);
            _unassignedVolume += removed;
            for (int p = 0; p < due; p++)
            {
                float spread = width * ((float)_random.NextDouble() - 0.5f) * 0.8f;
                float jitter = 0.9f + 0.2f * (float)_random.NextDouble();
                var emitParams = new ParticleSystem.EmitParams
                {
                    position = lip + outward * RimClearance + across * spread,
                    velocity = outward * (speed * jitter) + containerVelocity,
                    startSize = size,
                    startLifetime = StreamLifetime,
                    startColor = color,
                    applyShapeToPosition = false
                };
                _system.Emit(emitParams, 1);
            }
        }

        private void LateUpdate()
        {
            int count = _system.GetParticles(_particles);
            _system.GetCustomParticleData(_volumes, ParticleSystemCustomData.Custom1);
            AssignNewVolumes(count);
            if (count == 0)
            {
                AirborneVolume = 0f;
                return;
            }

            int receivers = FindReceivers(count);
            float deltaTime = Mathf.Max(Time.deltaTime, 1e-4f);
            float floor = _floor != null ? _floor.position.y : _slosh.BottomPoint.y - FallLimit;
            float airborne = 0f;
            for (int i = 0; i < count; i++)
            {
                ParticleSystem.Particle particle = _particles[i];
                float volume = _volumes[i].x;
                Vector3 now = particle.position;
                Vector3 before = now - particle.velocity * deltaTime;
                bool gone = false;
                for (int r = 0; r < receivers && !gone; r++)
                {
                    switch (Arrival(r, before, now))
                    {
                        case ArrivalKind.ThroughOpening:
                            // Whatever does not fit overflows the receiver's rim (or is lost if it cannot pour).
                            float taken = _receivers[r].AddLiquid(volume);
                            float surplus = volume - taken;
                            LiquidPour receiverPour = _receiverPours[r];
                            if (surplus > 0f && receiverPour != null && receiverPour.isActiveAndEnabled)
                            {
                                receiverPour.AcceptOverflow(surplus);
                                taken = volume;
                            }

                            DeliveredVolume += taken;
                            LostVolume += volume - taken;
                            gone = true;
                            break;
                        case ArrivalKind.OnGlass:
                            LostVolume += volume;
                            gone = true;
                            break;
                    }
                }

                if (!gone && (now.y < floor || particle.remainingLifetime <= deltaTime))
                {
                    LostVolume += volume;
                    gone = true;
                }

                if (gone)
                {
                    // Ended at the next simulation step, not here: a zero lifetime would make SetParticles drop it and
                    // shift the custom data out of line. Hidden meanwhile, and carrying nothing.
                    particle.remainingLifetime = EndingLifetime;
                    particle.startSize = 0f;
                    _particles[i] = particle;
                    _volumes[i] = Vector4.zero;
                }
                else
                {
                    airborne += volume;
                }
            }

            AirborneVolume = airborne;
            // Particles first: SetParticles resets the custom data of the particles it writes.
            _system.SetParticles(_particles, count);
            _system.SetCustomParticleData(_volumes, ParticleSystemCustomData.Custom1);
        }

        /// <summary>
        /// Gives this frame's removed volume to the particles emitted for it (new particles carry no volume yet),
        /// shared equally. If none survived to be counted, the volume is lost.
        /// </summary>
        private void AssignNewVolumes(int count)
        {
            if (_unassignedVolume <= 0f)
            {
                return;
            }

            int fresh = 0;
            for (int i = 0; i < count; i++)
            {
                if (IsFresh(i))
                {
                    fresh++;
                }
            }

            if (fresh == 0)
            {
                LostVolume += _unassignedVolume;
                _unassignedVolume = 0f;
                return;
            }

            float share = _unassignedVolume / fresh;
            for (int i = 0; i < count; i++)
            {
                if (IsFresh(i))
                {
                    _volumes[i] = new Vector4(share, 0f, 0f, 0f);
                }
            }

            _unassignedVolume = 0f;
        }

        /// <summary>A particle emitted this frame: carrying no volume yet and not one that was ended.</summary>
        private bool IsFresh(int i)
        {
            return _volumes[i].x <= 0f && _particles[i].remainingLifetime > EndingLifetime;
        }

        /// <summary>
        /// Collects the other containers (with liquid and openings) whose pick proxies overlap the stream's bounds.
        /// </summary>
        private int FindReceivers(int count)
        {
            Vector3 min = _particles[0].position;
            Vector3 max = min;
            for (int i = 1; i < count; i++)
            {
                min = Vector3.Min(min, _particles[i].position);
                max = Vector3.Max(max, _particles[i].position);
            }

            Vector3 margin = Vector3.one * 0.05f;
            int hits = Physics.OverlapBoxNonAlloc(0.5f * (min + max), 0.5f * (max - min) + margin, _overlaps,
                Quaternion.identity, _pickMask, QueryTriggerInteraction.Collide);
            int receivers = 0;
            for (int h = 0; h < hits; h++)
            {
                LiquidSlosh slosh = _overlaps[h].GetComponentInParent<LiquidSlosh>();
                if (slosh == null || slosh == _slosh)
                {
                    continue;
                }

                var openings = slosh.GetComponent<ITankOpenings>();
                var volume = slosh.GetComponent<ITankVolume>();
                if (openings == null || volume == null || Contains(slosh, receivers))
                {
                    continue;
                }

                _receivers[receivers] = slosh;
                _receiverOpenings[receivers] = openings;
                _receiverVolumes[receivers] = volume;
                // Optional: lets a receiver that is already full spill the surplus over its own rim.
                _receiverPours[receivers] = slosh.GetComponentInChildren<LiquidPour>();
                receivers++;
            }

            return receivers;
        }

        private bool Contains(LiquidSlosh slosh, int receivers)
        {
            for (int r = 0; r < receivers; r++)
            {
                if (_receivers[r] == slosh)
                {
                    return true;
                }
            }

            return false;
        }

        private enum ArrivalKind
        {
            None,
            ThroughOpening,
            OnGlass
        }

        /// <summary>How a particle moving from <paramref name="before"/> to <paramref name="now"/> meets receiver <paramref name="r"/>.</summary>
        private ArrivalKind Arrival(int r, Vector3 before, Vector3 now)
        {
            Transform receiver = ((Component)_receiverOpenings[r]).transform;
            Quaternion toLocal = Quaternion.Inverse(receiver.rotation);
            Vector3 localBefore = toLocal * (before - receiver.position);
            Vector3 localNow = toLocal * (now - receiver.position);
            ITankOpenings openings = _receiverOpenings[r];
            for (int o = 0; o < openings.OpeningCount; o++)
            {
                ContainerOpening opening = openings.GetOpening(o);
                bool inwards = Vector3.Dot(localNow - localBefore, opening.Normal) < 0f;
                if (inwards && OpeningMath.CrossesOpening(opening, localBefore, localNow))
                {
                    return ArrivalKind.ThroughOpening;
                }
            }

            // Inside the receiver without passing an opening: it went through the glass, i.e. it hit the glass. The
            // bounds check matters above an open top, where the distance to the side walls alone reads as inside.
            ITankVolume volume = _receiverVolumes[r];
            return volume.LocalBounds.Contains(localNow) && volume.SignedDistanceToWall(now, out _) > 0f
                ? ArrivalKind.OnGlass
                : ArrivalKind.None;
        }

        /// <summary>The liquid's colour, slightly lightened (a stream is thinner than the glassful), mostly opaque.</summary>
        private Color StreamColor()
        {
            LiquidPreset preset = _slosh.Preset;
            Color water = preset != null ? preset.WaterColor : new Color(0.08f, 0.42f, 0.48f, 1f);
            Color color = Color.Lerp(new Color(water.r, water.g, water.b, 1f), Color.white, 0.15f);
            color.a = 0.9f;
            return color;
        }

        private void OnValidate()
        {
            // Enough for a continuous stream; beyond 2048 the per-frame checks get costly.
            _maxParticles = Mathf.Clamp(_maxParticles, 32, 2048);
            // Below 30/s the stream breaks into beads; the per-frame cap limits it anyway.
            _particlesPerSecond = Mathf.Clamp(_particlesPerSecond, 30f, 1440f);
            // 1 = true width; beyond 5 a trickle would look like a hose.
            _visualScale = Mathf.Clamp(_visualScale, 1f, 5f);
        }
    }
}
