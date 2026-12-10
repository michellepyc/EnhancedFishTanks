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
    /// Lives on a child of the container with a <see cref="ParticleSystem"/> (assign the droplet material on its
    /// renderer; <see cref="LiquidParticles"/> configures the rest). The container needs an
    /// <see cref="ITankOpenings"/> (both built-in tank volumes are) and a <see cref="LiquidSlosh"/>.
    /// </para>
    /// <para>
    /// Each frame, for each opening, the head h is the height of the sloshing surface above the opening's lowest edge
    /// point (<see cref="OpeningMath.LowestEdgePoint"/>), so waves spill over the rim in bursts. With h above
    /// <see cref="MinimumHead"/> liquid leaves at <see cref="OpeningMath.PourRate"/> (a weir over the edge, a
    /// glugging orifice once the opening is under the surface, slower for viscous liquids), never more in one step
    /// than lies above the edge (<see cref="LiquidSlosh.LiquidAbove"/>), so a big opening cannot overshoot it.
    /// </para>
    /// <para>
    /// The removed volume rides on the stream particles, so it is conserved: in the air
    /// (<see cref="AirborneVolume"/>), delivered to another container (<see cref="DeliveredVolume"/>), or lost on the
    /// floor or on glass (<see cref="LostVolume"/>). Receivers are found once per frame through their trigger pick
    /// proxies (<see cref="ContainerCrossing"/>); a particle whose step went in through one of a receiver's openings is
    /// added with <see cref="LiquidSlosh.AddLiquid"/>, and what a full receiver cannot hold runs over its own rim
    /// (<see cref="AcceptOverflow"/>). Nothing is allocated per frame.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ParticleSystem))]
    public sealed class LiquidPour : MonoBehaviour
    {
        /// <summary>Heads (m) at or below this do not pour: a film too thin to break over the rim.</summary>
        public const float MinimumHead = 2e-4f;

        // The stream's particles live at most this long (s); the floor normally ends them sooner.
        private const float StreamLifetime = 3f;

        // How far below the container's bottom the stream falls when no floor is assigned (m).
        private const float FallLimit = 1f;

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

        // Stream particles emitted per emitter per frame at most, and openings with their own emission clock (a box
        // has at most six; any further ones share the last clock).
        private const int MaxEmitsPerFrame = 24;
        private const int MaxOpenings = 6;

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

        private LiquidParticles _stream;
        private ContainerCrossing _crossing;
        private LiquidSlosh _slosh;
        private ITankOpenings _openings;
        private ITankMotionSource _motion;
        private Transform _container;
        private System.Random _random;

        // One emission clock per opening, and the last one for the overflow.
        private readonly EmissionClock[] _clocks = new EmissionClock[MaxOpenings + 1];
        private float _unassignedVolume;
        private float _airborne;
        private float _overflowVolume;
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

        /// <summary>
        /// Volume (m³) of the stream in the air right now, including what has just left the rim this frame and is
        /// handed to its particles at the end of the frame. <see cref="PouredVolume"/> always equals
        /// <see cref="DeliveredVolume"/> + <see cref="LostVolume"/> + this.
        /// </summary>
        public float AirborneVolume => _airborne + _unassignedVolume;

        /// <summary>True while liquid is leaving through an opening this frame.</summary>
        public bool IsPouring { get; private set; }

        /// <summary>Number of stream particles in the air right now.</summary>
        public int ParticleCount => _stream != null ? _stream.AliveCount : 0;

        /// <summary>
        /// Liquid poured into this container beyond full (m³): it spills over the rim this frame (anywhere around a
        /// level rim), counted in <see cref="PouredVolume"/>.
        /// </summary>
        public void AcceptOverflow(float volume)
        {
            if (volume > 0f)
            {
                _overflowVolume += volume;
            }
        }

        private void Awake()
        {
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
            _crossing = new ContainerCrossing();
            // Each particle stretched over about one frame of its travel, so the column reads as continuous.
            _stream = new LiquidParticles(GetComponent<ParticleSystem>(), _maxParticles, StreamLifetime, 0.015f, 1f,
                carriesVolume: true);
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
            for (int i = 0; i < _openings.OpeningCount; i++)
            {
                ContainerOpening opening = _openings.GetOpening(i);
                Vector3 lipLocal = OpeningMath.LowestEdgePoint(opening, upLocal);
                Vector3 lip = _container.TransformPoint(lipLocal);
                float wave = _slosh.SurfaceHeightOffset(lip);
                float head = surfaceHeight + wave - lip.y;
                if (head <= MinimumHead)
                {
                    continue;
                }

                // Never more than lies above the edge (with the wave there counted in).
                float flow = Flow(opening, upLocal, head, surfaceHeight);
                float removed = _slosh.RemoveLiquid(Mathf.Min(flow * deltaTime, _slosh.LiquidAbove(lip.y - wave)));
                if (removed <= 0f)
                {
                    continue;
                }

                IsPouring = true;
                PouredVolume += removed;
                EmitStream(ref _clocks[Mathf.Min(i, MaxOpenings - 1)], opening, lipLocal, head, flow, removed, rotation,
                    deltaTime);
            }
        }

        /// <summary>
        /// Flow (m³/s) through one opening with the given head (<see cref="OpeningMath.PourRate"/>): submerged once
        /// even its highest edge point is under the sloshing surface.
        /// </summary>
        private float Flow(in ContainerOpening opening, Vector3 upLocal, float head, float surfaceHeight)
        {
            Vector3 highest = _container.TransformPoint(OpeningMath.LowestEdgePoint(opening, -upLocal));
            bool submerged = surfaceHeight + _slosh.SurfaceHeightOffset(highest) > highest.y;
            float centreDepth = surfaceHeight - _container.TransformPoint(opening.Centre).y;
            return OpeningMath.PourRate(opening, upLocal, head, submerged, centreDepth, _slosh.KinematicViscosity);
        }

        /// <summary>Emits the overflow received since the last frame over the lowest opening's lowest edge.</summary>
        private void SpillOverflow(Quaternion rotation, Vector3 upLocal, float deltaTime)
        {
            if (_overflowVolume <= 0f || _openings.OpeningCount == 0)
            {
                return;
            }

            ContainerOpening opening = LowestOpening(upLocal);
            IsPouring = true;
            PouredVolume += _overflowVolume;
            float flow = _overflowVolume / deltaTime;
            bool level = Mathf.Abs(Vector3.Dot(upLocal, opening.AxisU)) < 1e-3f &&
                         Mathf.Abs(Vector3.Dot(upLocal, opening.AxisV)) < 1e-3f;
            ref EmissionClock clock = ref _clocks[MaxOpenings];
            if (level)
            {
                EmitRunOver(ref clock, opening, flow, _overflowVolume, rotation, deltaTime);
            }
            else
            {
                EmitStream(ref clock, opening, OpeningMath.LowestEdgePoint(opening, upLocal), OverflowHead, flow,
                    _overflowVolume, rotation, deltaTime);
            }

            _overflowVolume = 0f;
        }

        /// <summary>The opening whose lowest edge point is lowest: where a brim-full container runs over first.</summary>
        private ContainerOpening LowestOpening(Vector3 upLocal)
        {
            ContainerOpening lowest = _openings.GetOpening(0);
            float lowestLevel = Vector3.Dot(OpeningMath.LowestEdgePoint(lowest, upLocal), upLocal);
            for (int i = 1; i < _openings.OpeningCount; i++)
            {
                ContainerOpening opening = _openings.GetOpening(i);
                float level = Vector3.Dot(OpeningMath.LowestEdgePoint(opening, upLocal), upLocal);
                if (level < lowestLevel)
                {
                    lowest = opening;
                    lowestLevel = level;
                }
            }

            return lowest;
        }

        /// <summary>
        /// Emits stream particles at the lip: spread across the spilling width, leaving outwards over the edge at a
        /// fraction of √(2gh) plus the container's own velocity, drawn as wide as a round jet carrying the flow,
        /// d = 2√(Q / (π v)), never wider than the sheet over the edge.
        /// </summary>
        private void EmitStream(ref EmissionClock clock, in ContainerOpening opening, Vector3 lipLocal, float head,
            float flow, float volume, Quaternion rotation, float deltaTime)
        {
            Vector3 lip = _container.TransformPoint(lipLocal);
            // Outward over the edge: from the opening's centre to the lip, within the opening's plane, tipped out.
            Vector3 radial = Radial(opening, lipLocal, rotation);
            Vector3 normal = rotation * opening.Normal;
            Vector3 across = Vector3.Cross(normal, radial);
            Vector3 outward = (radial + 0.5f * normal).normalized;
            float speed = ExitSpeedFactor * Mathf.Sqrt(2f * SloshMath.Gravity * head);
            Vector3 containerVelocity = _motion != null
                ? _motion.LinearVelocity + Vector3.Cross(_motion.AngularVelocity, lip - _container.position)
                : Vector3.zero;

            float width = OpeningMath.SpillWidth(opening, Quaternion.Inverse(rotation) * Vector3.up, head);
            float jet = 2f * Mathf.Sqrt(flow / (Mathf.PI * Mathf.Max(speed, 0.05f)));
            float size = Mathf.Clamp(jet, MinimumStreamWidth, Mathf.Max(width, MinimumStreamWidth)) * _visualScale;
            Color color = LiquidParticles.ThinLiquidColor(_slosh.Preset, 0.15f, 0.9f);

            int due = clock.Due(_particlesPerSecond, deltaTime, 1, MaxEmitsPerFrame);
            _unassignedVolume += volume;
            for (int p = 0; p < due; p++)
            {
                float spread = width * ((float)_random.NextDouble() - 0.5f) * 0.8f;
                float jitter = 0.9f + 0.2f * (float)_random.NextDouble();
                _stream.Emit(lip + outward * RimClearance + across * spread,
                    outward * (speed * jitter) + containerVelocity, size, color, StreamLifetime);
            }
        }

        /// <summary>
        /// A level rim has no lowest point: a brim-full container runs over all around it, as a thin film of
        /// thickness Q / (perimeter · v). Each particle leaves from a random point of the rim, slowly outwards.
        /// </summary>
        private void EmitRunOver(ref EmissionClock clock, in ContainerOpening opening, float flow, float volume,
            Quaternion rotation, float deltaTime)
        {
            float film = flow / (OpeningMath.Perimeter(opening) * OverflowSpeed);
            float size = Mathf.Clamp(film, MinimumStreamWidth, MaximumRunOverWidth) * _visualScale;
            Color color = LiquidParticles.ThinLiquidColor(_slosh.Preset, 0.15f, 0.9f);
            int due = clock.Due(_particlesPerSecond, deltaTime, 1, MaxEmitsPerFrame);
            _unassignedVolume += volume;
            for (int p = 0; p < due; p++)
            {
                Vector3 rimLocal = OpeningMath.RimPoint(opening, (float)_random.NextDouble());
                Vector3 radial = Radial(opening, rimLocal, rotation);
                _stream.Emit(_container.TransformPoint(rimLocal) + radial * RimClearance, radial * OverflowSpeed, size,
                    color, StreamLifetime);
            }
        }

        /// <summary>World direction from the opening's centre to an edge point (the opening's U axis at its centre).</summary>
        private static Vector3 Radial(in ContainerOpening opening, Vector3 edgeLocal, Quaternion rotation)
        {
            Vector3 radial = rotation * (edgeLocal - opening.Centre);
            return radial.sqrMagnitude > 1e-10f ? radial.normalized : rotation * opening.AxisU;
        }

        private void LateUpdate()
        {
            int count = _stream.Read();
            AssignNewVolumes(count);
            if (count == 0)
            {
                _airborne = 0f;
                return;
            }

            _stream.Bounds(out Vector3 min, out Vector3 max);
            _crossing.FindNear(min, max, _slosh);
            float deltaTime = Mathf.Max(Time.deltaTime, 1e-4f);
            float floor = _floor != null ? _floor.position.y : _slosh.BottomPoint.y - FallLimit;
            float airborne = 0f;
            for (int i = 0; i < count; i++)
            {
                if (_stream.IsEnded(i))
                {
                    continue;
                }

                float volume = _stream.Volume(i);
                Vector3 now = _stream.Position(i);
                if (Arrive(volume, now - _stream.Velocity(i) * deltaTime, now))
                {
                    _stream.End(i);
                }
                else if (now.y < floor || _stream.RemainingLifetime(i) <= deltaTime)
                {
                    // On the floor, or at the end of its life: gone.
                    LostVolume += volume;
                    _stream.End(i);
                }
                else
                {
                    airborne += volume;
                }
            }

            _airborne = airborne;
            _stream.Write();
        }

        /// <summary>
        /// Settles a particle carrying <paramref name="volume"/> whose step met another container: into it through an
        /// opening (delivered; a full receiver runs the surplus over its rim), or on its glass (lost). Returns true if
        /// the particle is done.
        /// </summary>
        private bool Arrive(float volume, Vector3 before, Vector3 now)
        {
            for (int r = 0; r < _crossing.Count; r++)
            {
                LiquidSlosh receiver = _crossing.Found(r);
                switch (ContainerCrossing.Cross(receiver, before, now))
                {
                    case CrossingKind.EnteredThroughOpening:
                        float taken = receiver.AddLiquid(volume);
                        float surplus = volume - taken;
                        LiquidPour receiverPour = receiver.Pour;
                        if (surplus > 0f && receiverPour != null && receiverPour.isActiveAndEnabled)
                        {
                            receiverPour.AcceptOverflow(surplus);
                            taken = volume;
                        }

                        DeliveredVolume += taken;
                        LostVolume += volume - taken;
                        return true;
                    case CrossingKind.HitGlass:
                        LostVolume += volume;
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Gives the volume removed since the last write to the particles emitted for it (new particles carry no
        /// volume yet), shared equally. If none survived to be counted, the volume is lost.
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

            if (fresh > 0)
            {
                float share = _unassignedVolume / fresh;
                for (int i = 0; i < count; i++)
                {
                    if (IsFresh(i))
                    {
                        _stream.SetVolume(i, share);
                    }
                }
            }
            else
            {
                LostVolume += _unassignedVolume;
            }

            _unassignedVolume = 0f;
        }

        /// <summary>A particle emitted since the last write: carrying no volume yet and not one that was ended.</summary>
        private bool IsFresh(int i)
        {
            return _stream.Volume(i) <= 0f && !_stream.IsEnded(i);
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
