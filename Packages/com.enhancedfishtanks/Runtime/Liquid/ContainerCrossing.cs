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
    /// particle moving from one point to another meets a container with openings, and finds the other containers near
    /// a cloud of particles through their trigger pick proxies, without allocating.
    /// </summary>
    /// <remarks>
    /// A point is inside a container when it is within the container's local bounds and on the inner side of its
    /// walls (<see cref="ITankVolume.SignedDistanceToWall"/> &gt; 0); the bounds matter above an open top, where the
    /// distance to the side walls alone would read as inside. A step that changes inside/outside crosses an opening
    /// if its segment passes through one (<see cref="OpeningMath.CrossesOpening"/>), otherwise it went through glass.
    /// </remarks>
    internal sealed class ContainerCrossing
    {
        /// <summary>Most containers found per query.</summary>
        public const int Capacity = 8;

        private readonly Collider[] _overlaps = new Collider[Capacity];
        private readonly LiquidSlosh[] _sloshes = new LiquidSlosh[Capacity];
        private readonly ITankOpenings[] _openings = new ITankOpenings[Capacity];
        private readonly ITankVolume[] _volumes = new ITankVolume[Capacity];
        private readonly LiquidPour[] _pours = new LiquidPour[Capacity];
        private readonly int _pickMask = LayerMask.GetMask(TankDragController.PickLayerName);

        /// <summary>Number of containers found by the last <see cref="FindNear"/>.</summary>
        public int Count { get; private set; }

        /// <summary>Liquid of found container <paramref name="index"/>.</summary>
        public LiquidSlosh Slosh(int index)
        {
            return _sloshes[index];
        }

        /// <summary>Pouring component of found container <paramref name="index"/>, or null.</summary>
        public LiquidPour Pour(int index)
        {
            return _pours[index];
        }

        /// <summary>How the step from <paramref name="before"/> to <paramref name="now"/> met found container <paramref name="index"/>.</summary>
        public CrossingKind Cross(int index, Vector3 before, Vector3 now)
        {
            return Cross(_openings[index], _volumes[index], before, now);
        }

        /// <summary>
        /// Finds the containers (with liquid, a volume and openings) whose pick proxies overlap the box
        /// [<paramref name="min"/>, <paramref name="max"/>] grown by 5 cm, except <paramref name="exclude"/>.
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
                if (slosh == null || slosh == exclude || Contains(slosh, count))
                {
                    continue;
                }

                var openings = slosh.GetComponent<ITankOpenings>();
                var volume = slosh.GetComponent<ITankVolume>();
                if (openings == null || volume == null)
                {
                    continue;
                }

                _sloshes[count] = slosh;
                _openings[count] = openings;
                _volumes[count] = volume;
                // Optional: lets a receiver that is already full spill the surplus over its own rim.
                _pours[count] = slosh.GetComponentInChildren<LiquidPour>();
                count++;
            }

            Count = count;
        }

        /// <summary>
        /// How the step from <paramref name="before"/> to <paramref name="now"/> (world) met a container, taking both
        /// ends in the container's current pose.
        /// </summary>
        public static CrossingKind Cross(ITankOpenings openings, ITankVolume volume, Vector3 before, Vector3 now)
        {
            Transform container = ((Component)openings).transform;
            Quaternion toLocal = Quaternion.Inverse(container.rotation);
            return CrossLocal(openings, volume, toLocal * (before - container.position),
                toLocal * (now - container.position));
        }

        /// <summary>
        /// How a step between two points in the container's local space met it. Taking the start in the container's
        /// previous pose and the end in its current one also catches a moving wall sweeping past a particle.
        /// </summary>
        public static CrossingKind CrossLocal(ITankOpenings openings, ITankVolume volume, Vector3 localBefore,
            Vector3 localNow)
        {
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

            Transform container = ((Component)openings).transform;
            bool wasInside = IsInside(volume, container, localBefore);
            bool isInside = IsInside(volume, container, localNow);
            return wasInside != isInside ? CrossingKind.HitGlass : CrossingKind.None;
        }

        /// <summary>
        /// Inside the container: within its local bounds and on the inner side of its walls. Tank volumes ignore
        /// scale, so local and world space differ by the container's position and rotation only.
        /// </summary>
        public static bool IsInside(ITankVolume volume, Transform container, Vector3 local)
        {
            return volume.LocalBounds.Contains(local) &&
                   volume.SignedDistanceToWall(container.position + container.rotation * local, out _) > 0f;
        }

        private bool Contains(LiquidSlosh slosh, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (_sloshes[i] == slosh)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
