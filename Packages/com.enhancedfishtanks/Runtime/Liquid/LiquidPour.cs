using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// Pouring: when the liquid's surface rises above the lowest edge of one of the container's openings (a tilted
    /// cup, a bottle turned over, a tank with an open side), the container loses liquid through it. The liquid that
    /// leaves is not drawn and is gone (there is no refill).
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
    /// (<see cref="LiquidSlosh.LiquidAbove"/>), so a big opening cannot overshoot it. Nothing is allocated per frame.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(LiquidSlosh))]
    public sealed class LiquidPour : MonoBehaviour
    {
        private LiquidSlosh _slosh;
        private ITankOpenings _openings;
        private bool _hasLoggedMissing;

        /// <summary>Total volume (m³) that has left the container through its openings.</summary>
        public float PouredVolume { get; private set; }

        /// <summary>True while liquid is leaving through an opening this frame.</summary>
        public bool IsPouring { get; private set; }

        private void Awake()
        {
            _slosh = GetComponent<LiquidSlosh>();
            _openings = GetComponent<ITankOpenings>();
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

        private void Update()
        {
            IsPouring = false;
            float deltaTime = Time.deltaTime;
            if (!(deltaTime > 0f) || _slosh.LiquidVolume <= 0f)
            {
                return;
            }

            Transform container = transform;
            Vector3 upLocal = Quaternion.Inverse(container.rotation) * Vector3.up;
            float surfaceHeight = _slosh.SurfacePoint.y;
            for (int i = 0; i < _openings.OpeningCount; i++)
            {
                ContainerOpening opening = _openings.GetOpening(i);
                Vector3 lip = container.TransformPoint(OpeningMath.LowestEdgePoint(opening, upLocal));
                float wave = _slosh.SurfaceHeightOffset(lip);
                float head = surfaceHeight + wave - lip.y;
                if (head <= OpeningMath.HeldFilm)
                {
                    continue;
                }

                // Never more than lies above the edge (with the wave there counted in).
                float flow = Flow(container, opening, upLocal, head, surfaceHeight);
                float removed = _slosh.RemoveLiquid(Mathf.Min(flow * deltaTime, _slosh.LiquidAbove(lip.y - wave)));
                if (removed > 0f)
                {
                    IsPouring = true;
                    PouredVolume += removed;
                }
            }
        }

        /// <summary>
        /// Flow (m³/s) through one opening with the given head (<see cref="OpeningMath.PourRate"/>): submerged once
        /// even its highest edge point is under the sloshing surface.
        /// </summary>
        private float Flow(Transform container, in ContainerOpening opening, Vector3 upLocal, float head,
            float surfaceHeight)
        {
            Vector3 highest = container.TransformPoint(OpeningMath.LowestEdgePoint(opening, -upLocal));
            bool submerged = surfaceHeight + _slosh.SurfaceHeightOffset(highest) > highest.y;
            float centreDepth = surfaceHeight - container.TransformPoint(opening.Centre).y;
            return OpeningMath.PourRate(opening, upLocal, head, submerged, centreDepth, _slosh.KinematicViscosity);
        }
    }
}
