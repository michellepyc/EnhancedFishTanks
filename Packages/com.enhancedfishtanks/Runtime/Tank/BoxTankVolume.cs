using UnityEngine;

namespace EnhancedFishtanks.Tank
{
    /// <summary>
    /// The inner volume of a rectangular tank, as an <see cref="ITankVolume"/>: walls defined by math, not by
    /// physics colliders.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The box is centred on this transform and aligned with its axes. Its size comes only from
    /// <see cref="InnerSize"/>; transform scale is ignored, so the tank root must keep a uniform scale of 1 (a
    /// warning is logged once otherwise). That keeps distances in metres and makes the same numbers drive the
    /// liquid shader, the slosh frequency and agent containment.
    /// </para>
    /// <para>
    /// Queries convert a world point into local space with the tank's position and rotation, evaluate the pure
    /// functions in <see cref="VolumeMath"/>, and rotate the results back to world space.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class BoxTankVolume : MonoBehaviour, ITankVolume, ITankOpenings
    {
        /// <summary>Smallest allowed inner dimension (m); below 1 cm the liquid and slosh maths degenerate.</summary>
        public const float MinimumInnerDimension = 0.01f;

        /// <summary>Tolerance on transform scale before the "uniform scale 1" warning is raised.</summary>
        private const float ScaleTolerance = 1e-3f;

        [Tooltip("Inner (liquid-holding) size of the tank in metres: width (X) × height (Y) × depth (Z).")]
        [SerializeField]
        private Vector3 _innerSize = new Vector3(1.0f, 0.6f, 0.5f);

        [Tooltip("Faces with no glass: liquid pours out through them and spray can fly through them. Re-bake the " +
                 "container meshes after changing this so the glass matches.")]
        [SerializeField]
        private BoxFaces _openFaces = BoxFaces.Top;

        private bool _hasWarnedAboutScale;
        private bool _hasWarnedAboutRandom;

        /// <summary>Inner size of the tank in metres (X width, Y height, Z depth).</summary>
        public Vector3 InnerSize
        {
            get => _innerSize;
            set => _innerSize = ClampSize(value);
        }

        /// <summary>Faces of the box that have no glass.</summary>
        public BoxFaces OpenFaces
        {
            get => _openFaces;
            set => _openFaces = value;
        }

        /// <inheritdoc />
        public int OpeningCount => OpeningMath.FaceCount(_openFaces);

        /// <inheritdoc />
        public ContainerOpening GetOpening(int index)
        {
            return OpeningMath.BoxOpening(HalfExtents, _openFaces, index);
        }

        /// <summary>Half of <see cref="InnerSize"/>, in metres.</summary>
        public Vector3 HalfExtents => 0.5f * _innerSize;

        /// <inheritdoc />
        public Bounds LocalBounds => new Bounds(Vector3.zero, _innerSize);

        /// <inheritdoc />
        public float SignedDistanceToWall(Vector3 worldPosition, out Vector3 inwardNormal)
        {
            WarnIfScaled();
            float distance = VolumeMath.BoxSignedDistance(ToLocal(worldPosition), HalfExtents,
                out Vector3 localNormal);
            inwardNormal = transform.rotation * localNormal;
            return distance;
        }

        /// <inheritdoc />
        public Vector3 ClosestPointInside(Vector3 worldPosition, float margin)
        {
            WarnIfScaled();
            return ToWorld(VolumeMath.BoxClosestPointInside(ToLocal(worldPosition), HalfExtents, margin));
        }

        /// <inheritdoc />
        /// <remarks>
        /// If <paramref name="random"/> is null the tank centre is returned and an error is logged once, so a
        /// wiring mistake is visible without flooding the console or throwing inside a spawn loop.
        /// </remarks>
        public Vector3 RandomPointInside(float margin, System.Random random)
        {
            WarnIfScaled();
            if (random == null)
            {
                if (!_hasWarnedAboutRandom)
                {
                    Debug.LogError("BoxTankVolume.RandomPointInside needs a System.Random; returning the centre.",
                        this);
                    _hasWarnedAboutRandom = true;
                }

                return transform.position;
            }

            return ToWorld(VolumeMath.BoxRandomPointInside(HalfExtents, margin, random));
        }

        /// <summary>
        /// World → local using position and rotation only. Scale is deliberately excluded so that distances stay
        /// in metres even if someone scales the tank by mistake.
        /// </summary>
        private Vector3 ToLocal(Vector3 worldPosition)
        {
            return Quaternion.Inverse(transform.rotation) * (worldPosition - transform.position);
        }

        /// <summary>Local → world using position and rotation only (see <see cref="ToLocal"/>).</summary>
        private Vector3 ToWorld(Vector3 localPosition)
        {
            return transform.position + transform.rotation * localPosition;
        }

        private void WarnIfScaled()
        {
            if (_hasWarnedAboutScale)
            {
                return;
            }

            Vector3 scale = transform.lossyScale;
            if (Mathf.Abs(scale.x - 1f) > ScaleTolerance || Mathf.Abs(scale.y - 1f) > ScaleTolerance ||
                Mathf.Abs(scale.z - 1f) > ScaleTolerance)
            {
                Debug.LogWarning(
                    "BoxTankVolume ignores transform scale; set the tank's size with Inner Size and keep a " +
                    "uniform scale of 1 on the tank and its parents.", this);
                _hasWarnedAboutScale = true;
            }
        }

        private static Vector3 ClampSize(Vector3 size)
        {
            // Every dimension must be positive and large enough for the liquid maths to stay well conditioned.
            return new Vector3(
                Mathf.Max(size.x, MinimumInnerDimension),
                Mathf.Max(size.y, MinimumInnerDimension),
                Mathf.Max(size.z, MinimumInnerDimension));
        }

        private void OnValidate()
        {
            // See ClampSize: no zero or negative dimensions.
            _innerSize = ClampSize(_innerSize);
        }

        private void OnDrawGizmosSelected()
        {
            // Inner volume as a wire box in the tank's frame (position and rotation, no scale, like the queries).
            Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
            Gizmos.color = new Color(0.3f, 0.8f, 1f, 1f);
            Gizmos.DrawWireCube(Vector3.zero, _innerSize);
            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
