using EnhancedFishtanks.Input;
using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>How a particle's last step met a container.</summary>
    internal enum CrossingKind
    {
        /// <summary>Stayed inside, or stayed outside.</summary>
        None,

        /// <summary>Went in through one of the container's openings.</summary>
        EnteredThroughOpening,

        /// <summary>Came out through one of the container's openings.</summary>
        LeftThroughOpening,

        /// <summary>Went in or out anywhere else: through the glass, i.e. it hit the glass.</summary>
        HitGlass
    }

    /// <summary>
    /// Shared by the stream (<see cref="LiquidPour"/>) and the spray (<see cref="LiquidSplash"/>): decides how a
    /// particle's step meets a container, and finds the other containers near a cloud of particles through their
    /// trigger pick proxies, without allocating.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every container is seen through its <see cref="LiquidSlosh"/>, which knows its volume, its openings and the
    /// pose it had one update ago. A step's start is taken in that previous pose and its end in the current one, so a
    /// wall that moved (a shoved tank, a cup dragged under a stream) is seen sweeping past the particle.
    /// </para>
    /// <para>
    /// A point is inside a container when it is within the container's local bounds and on the inner side of its
    /// walls (<see cref="ITankVolume.SignedDistanceToWall"/> &gt; 0); the bounds matter above an open top, where the
    /// distance to the side walls alone would read as inside. A step that changes inside/outside crosses an opening
    /// if its segment passes through one (<see cref="OpeningMath.CrossesOpening"/>), otherwise it went through glass.
    /// </para>
    /// </remarks>
    internal sealed class ContainerCrossing
    {
        /// <summary>Most containers found per query.</summary>
        public const int Capacity = 8;

        private readonly Collider[] _overlaps = new Collider[Capacity];
        private readonly LiquidSlosh[] _found = new LiquidSlosh[Capacity];
        private readonly int _pickMask = LayerMask.GetMask(TankDragController.PickLayerName);

        /// <summary>Number of containers found by the last <see cref="FindNear"/>.</summary>
        public int Count { get; private set; }

        /// <summary>Found container <paramref name="index"/>.</summary>
        public LiquidSlosh Found(int index)
        {
            return _found[index];
        }

        /// <summary>
        /// Finds the containers with openings whose pick proxies overlap the box [<paramref name="min"/>,
        /// <paramref name="max"/>] grown by 5 cm, except <paramref name="exclude"/>.
        /// </summary>
        public void FindNear(Vector3 min, Vector3 max, LiquidSlosh exclude)
        {
            Vector3 margin = Vector3.one * 0.05f;
            int hits = Physics.OverlapBoxNonAlloc(0.5f * (min + max), 0.5f * (max - min) + margin, _overlaps,
                Quaternion.identity, _pickMask, QueryTriggerInteraction.Collide);
            int count = 0;
            for (int h = 0; h < hits; h++)
            {
                LiquidSlosh slosh = _overlaps[h].GetComponentInParent<LiquidSlosh>();
                if (slosh != null && slosh != exclude && slosh.Openings != null && !Contains(slosh, count))
                {
                    _found[count++] = slosh;
                }
            }

            Count = count;
        }

        /// <summary>
        /// How the step from <paramref name="before"/> to <paramref name="now"/> (world) met
        /// <paramref name="container"/>: the start in its previous pose, the end in its current one.
        /// </summary>
        public static CrossingKind Cross(LiquidSlosh container, Vector3 before, Vector3 now)
        {
            ITankOpenings openings = container.Openings;
            if (openings == null)
            {
                return CrossingKind.None;
            }

            Transform transform = container.transform;
            Vector3 localBefore = Quaternion.Inverse(container.PreviousRotation) * (before - container.PreviousPosition);
            Vector3 localNow = Quaternion.Inverse(transform.rotation) * (now - transform.position);
            for (int o = 0; o < openings.OpeningCount; o++)
            {
                ContainerOpening opening = openings.GetOpening(o);
                if (OpeningMath.CrossesOpening(opening, localBefore, localNow))
                {
                    return Vector3.Dot(localNow - localBefore, opening.Normal) < 0f
                        ? CrossingKind.EnteredThroughOpening
                        : CrossingKind.LeftThroughOpening;
                }
            }

            bool wasInside = IsInside(container, localBefore);
            bool isInside = IsInside(container, localNow);
            return wasInside != isInside ? CrossingKind.HitGlass : CrossingKind.None;
        }

        /// <summary>
        /// Inside the container: <paramref name="local"/> (in its current local space) is within its bounds and on
        /// the inner side of its walls. Tank volumes ignore scale, so local and world space differ by the container's
        /// position and rotation only.
        /// </summary>
        public static bool IsInside(LiquidSlosh container, Vector3 local)
        {
            ITankVolume volume = container.Volume;
            Transform transform = container.transform;
            return volume != null && volume.LocalBounds.Contains(local) &&
                   volume.SignedDistanceToWall(transform.position + transform.rotation * local, out _) > 0f;
        }

        private bool Contains(LiquidSlosh slosh, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (_found[i] == slosh)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
