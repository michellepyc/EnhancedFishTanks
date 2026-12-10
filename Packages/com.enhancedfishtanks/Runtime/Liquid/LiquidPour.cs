using EnhancedFishtanks.Input;
using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// Pouring: when the liquid's surface rises above the lowest edge of one of the container's openings (a tilted
    /// cup, a bottle turned over, a tank with an open side), the container loses liquid through it. The liquid falls
    /// in a stream; if the stream lands in another container's opening it fills that container, otherwise it is gone
    /// (on the floor or against glass; there is no refill).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Lives on the container next to its <see cref="LiquidSlosh"/>, whose tank volume must describe its openings
    /// (<see cref="ITankOpenings"/>; both built-in tank volumes do). Runs after the slosh has placed the surface.
    /// </para>
    /// <para>
    /// Each frame, for each opening, the head h is the height of the sloshing surface above the opening's lowest edge
    /// point (<see cref="OpeningMath.LowestEdgePoint"/>), so waves spill over the rim in bursts. With h above
    /// <see cref="OpeningMath.HeldFilm"/> (what surface tension holds on the rim) liquid leaves at
    /// <see cref="OpeningMath.PourRate"/> (a weir over the edge, a glugging orifice once the opening is under the
    /// surface, slower for viscous liquids), never more in one step than lies above the edge
    /// (<see cref="LiquidSlosh.LiquidAbove"/>), so a big opening cannot overshoot it.
    /// </para>
    /// <para>
    /// The stream leaves at a fraction of √(2gh): outwards over the edge, or straight out of an opening that is under
    /// the surface (an upturned bottle's neck); then it falls under gravity. Its path is traced in short steps. The
    /// first step that passes in through another container's opening (<see cref="OpeningMath.CrossesOpening"/>)
    /// delivers the liquid there at once (<see cref="LiquidSlosh.AddLiquid"/>; what a full container cannot take is
    /// lost); a step that ends inside another container's pick proxy without passing an opening has hit its glass; the
    /// floor ends the rest. Other containers are found through their trigger pick proxies on the
    /// <see cref="TankDragController.PickLayerName"/> layer, so every container that should catch liquid needs one.
    /// The strongest stream is drawn by an optional <see cref="LineRenderer"/> as wide as a round jet carrying the
    /// flow. Nothing is allocated per frame.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(LiquidSlosh))]
    public sealed class LiquidPour : MonoBehaviour
    {
        // Fraction of √(2gh) the liquid has as it leaves the edge (a weir's nappe leaves at about the critical speed).
        private const float ExitSpeedFactor = 0.6f;

        // The stream starts just outside the rim so it clears the glass (m).
        private const float RimClearance = 0.004f;

        // The stream's path: points and the time between them (s). 40 × 0.02 s covers a fall of about 3 m.
        private const int PathPoints = 40;
        private const float PathStep = 0.02f;

        // How far below the container's bottom the stream falls when no floor is assigned (m).
        private const float FallLimit = 1f;

        // Narrowest stream drawn (m), so a trickle stays visible; and how much the jet narrows by the end of its fall.
        private const float MinimumStreamWidth = 0.002f;
        private const float StreamEndWidth = 0.5f;

        // Most containers the stream is checked against.
        private const int MaxReceivers = 8;

        [Tooltip("Optional: the stream ends at the height of this transform (e.g. the table top). Without one it " +
                 "falls 1 m below the container.")]
        [SerializeField]
        private Transform _floor;

        [Tooltip("Optional: draws the stream (world-space line; give it a transparent material that uses vertex " +
                 "colour). Without one the liquid still pours, unseen.")]
        [SerializeField]
        private LineRenderer _stream;

        private LiquidSlosh _slosh;
        private ITankOpenings _openings;
        private int _pickMask;
        private bool _hasLoggedMissing;
        private Color _streamColour;
        private bool _hasColour;

        private readonly Vector3[] _path = new Vector3[PathPoints];
        private readonly Collider[] _overlaps = new Collider[MaxReceivers];
        private readonly LiquidSlosh[] _receivers = new LiquidSlosh[MaxReceivers];
        private readonly ITankOpenings[] _receiverOpenings = new ITankOpenings[MaxReceivers];
        private readonly Collider[] _receiverProxies = new Collider[MaxReceivers];
        private int _receiverCount;

        /// <summary>Total volume (m³) that has left the container through its openings.</summary>
        public float PouredVolume { get; private set; }

        /// <summary>
        /// Total volume (m³) of the stream that went into other containers. The rest of
        /// <see cref="PouredVolume"/> is lost (on the floor, against glass, or more than a full container took).
        /// </summary>
        public float DeliveredVolume { get; private set; }

        /// <summary>True while liquid is leaving through an opening this frame.</summary>
        public bool IsPouring { get; private set; }

        /// <summary>The line the stream is drawn with, or null (set up for drawing when assigned).</summary>
        public LineRenderer Stream
        {
            get => _stream;
            set
            {
                _stream = value;
                ConfigureStream();
            }
        }

        private void Awake()
        {
            _slosh = GetComponent<LiquidSlosh>();
            _openings = GetComponent<ITankOpenings>();
            _pickMask = LayerMask.GetMask(TankDragController.PickLayerName);
            ConfigureStream();

            if (_openings == null)
            {
                if (!_hasLoggedMissing)
                {
                    Debug.LogError("LiquidPour needs a tank volume with openings on the same GameObject; no pouring.",
                        this);
                    _hasLoggedMissing = true;
                }

                enabled = false;
            }
        }

        private void OnDisable()
        {
            if (_stream != null)
            {
                _stream.enabled = false;
            }
        }

        private void Update()
        {
            IsPouring = false;
            float deltaTime = Time.deltaTime;
            if (!(deltaTime > 0f) || _slosh.LiquidVolume <= 0f)
            {
                HideStream();
                return;
            }

            Transform container = transform;
            Quaternion rotation = container.rotation;
            Vector3 upLocal = Quaternion.Inverse(rotation) * Vector3.up;
            float surfaceHeight = _slosh.SurfacePoint.y;
            bool foundReceivers = false;
            float strongest = 0f;
            Vector3 drawStart = Vector3.zero;
            Vector3 drawVelocity = Vector3.zero;
            float drawWidth = 0f;
            for (int i = 0; i < _openings.OpeningCount; i++)
            {
                ContainerOpening opening = _openings.GetOpening(i);
                Vector3 lipLocal = OpeningMath.LowestEdgePoint(opening, upLocal);
                Vector3 lip = container.TransformPoint(lipLocal);
                float wave = _slosh.SurfaceHeightOffset(lip);
                float head = surfaceHeight + wave - lip.y;
                if (head <= OpeningMath.HeldFilm)
                {
                    continue;
                }

                // Never more than lies above the edge (with the wave there counted in).
                float flow = Flow(container, opening, upLocal, head, surfaceHeight, out bool submerged);
                float removed = _slosh.RemoveLiquid(Mathf.Min(flow * deltaTime, _slosh.LiquidAbove(lip.y - wave)));
                if (removed <= 0f)
                {
                    continue;
                }

                IsPouring = true;
                PouredVolume += removed;

                // Over an edge the liquid leaves outwards: from the opening's centre to the lip, within its plane,
                // tipped out. From a submerged opening (an upturned bottle's neck) it shoots straight out of it.
                Vector3 normal = rotation * opening.Normal;
                Vector3 outward = normal;
                if (!submerged)
                {
                    Vector3 radial = rotation * (lipLocal - opening.Centre);
                    radial = radial.sqrMagnitude > 1e-10f ? radial.normalized : rotation * opening.AxisU;
                    outward = (radial + 0.5f * normal).normalized;
                }

                float speed = ExitSpeedFactor * Mathf.Sqrt(2f * SloshMath.Gravity * head);
                Vector3 start = lip + outward * RimClearance;
                Vector3 velocity = outward * speed;

                // Fill the containers the stream falls into.
                if (!foundReceivers)
                {
                    FindReceivers(start);
                    foundReceivers = true;
                }

                Trace(start, velocity, out LiquidSlosh receiver);
                if (receiver != null)
                {
                    DeliveredVolume += receiver.AddLiquid(removed);
                }

                if (flow > strongest)
                {
                    strongest = flow;
                    drawStart = start;
                    drawVelocity = velocity;
                    // A round jet carrying the flow, d = 2√(Q / (π v)), never wider than the sheet over the edge.
                    float sheet = OpeningMath.SpillWidth(opening, upLocal, head);
                    float jet = 2f * Mathf.Sqrt(flow / (Mathf.PI * Mathf.Max(speed, 0.05f)));
                    drawWidth = Mathf.Clamp(jet, MinimumStreamWidth, Mathf.Max(sheet, MinimumStreamWidth));
                }
            }

            if (strongest > 0f)
            {
                DrawStream(drawStart, drawVelocity, drawWidth);
            }
            else
            {
                HideStream();
            }
        }

        /// <summary>
        /// Flow (m³/s) through one opening with the given head (<see cref="OpeningMath.PourRate"/>):
        /// <paramref name="submerged"/> once even its highest edge point is under the sloshing surface.
        /// </summary>
        private float Flow(Transform container, in ContainerOpening opening, Vector3 upLocal, float head,
            float surfaceHeight, out bool submerged)
        {
            Vector3 highest = container.TransformPoint(OpeningMath.LowestEdgePoint(opening, -upLocal));
            submerged = surfaceHeight + _slosh.SurfaceHeightOffset(highest) > highest.y;
            float centreDepth = surfaceHeight - container.TransformPoint(opening.Centre).y;
            return OpeningMath.PourRate(opening, upLocal, head, submerged, centreDepth, _slosh.KinematicViscosity);
        }

        /// <summary>
        /// Finds the other containers with openings whose pick proxies lie anywhere under the stream: in a box from
        /// <paramref name="start"/> down to the floor, as wide as the farthest a stream can be thrown.
        /// </summary>
        private void FindReceivers(Vector3 start)
        {
            float floor = FloorHeight();
            float drop = Mathf.Max(start.y - floor, 0f);
            // At most a few metres per second sideways for the whole fall.
            float reach = 0.1f + 2f * Mathf.Sqrt(2f * drop / SloshMath.Gravity);
            var centre = new Vector3(start.x, 0.5f * (start.y + floor), start.z);
            var halfSize = new Vector3(reach, 0.5f * drop + 0.05f, reach);
            int hits = Physics.OverlapBoxNonAlloc(centre, halfSize, _overlaps, Quaternion.identity, _pickMask,
                QueryTriggerInteraction.Collide);
            _receiverCount = 0;
            for (int h = 0; h < hits; h++)
            {
                LiquidSlosh slosh = _overlaps[h].GetComponentInParent<LiquidSlosh>();
                var openings = slosh != null ? slosh.GetComponent<ITankOpenings>() : null;
                if (openings != null && slosh != _slosh)
                {
                    _receivers[_receiverCount] = slosh;
                    _receiverOpenings[_receiverCount] = openings;
                    _receiverProxies[_receiverCount] = _overlaps[h];
                    _receiverCount++;
                }
            }
        }

        /// <summary>
        /// Traces the stream from <paramref name="start"/> into <see cref="_path"/> until it goes in through another
        /// container's opening (returned in <paramref name="receiver"/>; the path then goes on down to that container's
        /// liquid surface), hits another container's glass, reaches the floor, or runs out of points. Returns the
        /// number of points.
        /// </summary>
        private int Trace(Vector3 start, Vector3 velocity, out LiquidSlosh receiver)
        {
            receiver = null;
            float floor = FloorHeight();
            _path[0] = start;
            for (int n = 1; n < PathPoints; n++)
            {
                float t = n * PathStep;
                Vector3 a = _path[n - 1];
                Vector3 b = start + velocity * t + 0.5f * SloshMath.Gravity * t * t * Vector3.down;
                _path[n] = b;
                if (receiver != null)
                {
                    // Inside the receiver: on down to its liquid (or its floor when it is empty).
                    floor = Mathf.Max(receiver.SurfacePoint.y, receiver.BottomPoint.y);
                }
                else
                {
                    receiver = Enter(a, b, out bool hitGlass);
                    if (hitGlass)
                    {
                        return n + 1;
                    }
                }

                if (b.y <= floor)
                {
                    _path[n] = Vector3.Lerp(a, b, (a.y - floor) / Mathf.Max(a.y - b.y, 1e-6f));
                    return n + 1;
                }
            }

            return PathPoints;
        }

        /// <summary>
        /// The other container the step from <paramref name="a"/> to <paramref name="b"/> goes into through one of its
        /// openings, or null; <paramref name="hitGlass"/> if instead it ends inside a container's pick proxy without
        /// passing an opening.
        /// </summary>
        private LiquidSlosh Enter(Vector3 a, Vector3 b, out bool hitGlass)
        {
            hitGlass = false;
            for (int r = 0; r < _receiverCount; r++)
            {
                Transform other = _receivers[r].transform;
                Quaternion toLocal = Quaternion.Inverse(other.rotation);
                Vector3 localA = toLocal * (a - other.position);
                Vector3 localB = toLocal * (b - other.position);
                ITankOpenings openings = _receiverOpenings[r];
                for (int o = 0; o < openings.OpeningCount; o++)
                {
                    ContainerOpening opening = openings.GetOpening(o);
                    if (Vector3.Dot(localB - localA, opening.Normal) < 0f &&
                        OpeningMath.CrossesOpening(opening, localA, localB))
                    {
                        return _receivers[r];
                    }
                }

                if ((_receiverProxies[r].ClosestPoint(b) - b).sqrMagnitude < 1e-12f)
                {
                    // Inside the glass's box without passing an opening: it hit the glass.
                    hitGlass = true;
                    return null;
                }
            }

            return null;
        }

        private float FloorHeight()
        {
            return _floor != null ? _floor.position.y : _slosh.BottomPoint.y - FallLimit;
        }

        private void DrawStream(Vector3 start, Vector3 velocity, float width)
        {
            if (_stream == null)
            {
                return;
            }

            int count = Trace(start, velocity, out _);
            _stream.positionCount = count;
            _stream.SetPositions(_path);
            _stream.widthMultiplier = width;
            // A layer of the liquid as thick as the jet: water is a pale glint, cola dark brown. Set only on change.
            LiquidPreset preset = _slosh.Preset;
            Color color = preset != null
                ? LiquidEffectsMath.ThinLayerColor(preset.WaterColor, preset.Absorption, preset.AbsorptionPerChannel,
                    preset.ThicknessDarkening, width)
                : LiquidEffectsMath.ThinLayerColor(new Color(0.08f, 0.42f, 0.48f, 0.95f), 1.5f, Vector3.one, 0f, width);
            if (!_hasColour || ((Vector4)color - (Vector4)_streamColour).sqrMagnitude > 1e-4f)
            {
                _stream.startColor = color;
                _stream.endColor = color;
                _streamColour = color;
                _hasColour = true;
            }

            _stream.enabled = true;
        }

        /// <summary>Sets the stream's line up for drawing: world space, hidden until something pours.</summary>
        private void ConfigureStream()
        {
            if (_stream == null)
            {
                return;
            }

            _stream.useWorldSpace = true;
            _stream.positionCount = 0;
            _stream.enabled = false;
            // The jet accelerates as it falls, so it narrows (continuity: width ∝ 1/√v).
            _stream.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, StreamEndWidth);
            _hasColour = false;
        }

        private void HideStream()
        {
            if (_stream != null && _stream.enabled)
            {
                _stream.enabled = false;
            }
        }
    }
}
