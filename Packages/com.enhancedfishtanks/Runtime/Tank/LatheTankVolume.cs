using EnhancedFishtanks.Containers;
using UnityEngine;

namespace EnhancedFishtanks.Tank
{
    /// <summary>
    /// The inner volume of a lathed container (cup, bottle), as an <see cref="ITankVolume"/>: walls defined by a
    /// revolved radius profile, not by physics colliders.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The container's local frame has its origin at the centre of the inner floor and its axis along +Y; the
    /// liquid occupies 0 ≤ y ≤ H inside radius R(y) from the <see cref="LatheProfile"/>. Like
    /// <see cref="BoxTankVolume"/>, transform scale is ignored (dimensions come only from the profile) and a
    /// warning is logged once if the container is scaled.
    /// </para>
    /// <para>
    /// Distances are approximate on slanted parts of the profile (a bottle's shoulder); see
    /// <see cref="LatheMath.SignedDistance"/> and the write-up's limitations section.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class LatheTankVolume : MonoBehaviour, ITankVolume, ITankOpenings
    {
        private const float ScaleTolerance = 1e-3f;

        [Tooltip("The container's inner shape.")]
        [SerializeField]
        private LatheProfile _profile;

        // Copy of the profile's radii, refreshed when the profile (or its revision) changes.
        private readonly float[] _radii = new float[LatheProfile.SampleCount];
        private LatheProfile _cachedProfile;
        private int _cachedRevision = -1;
        private bool _hasCache;
        private float _height = 0.01f;

        private bool _hasWarnedAboutScale;
        private bool _hasLoggedMissingProfile;
        private bool _hasWarnedAboutRandom;

        /// <summary>The container's inner shape.</summary>
        public LatheProfile Profile
        {
            get => _profile;
            set => _profile = value;
        }

        /// <summary>Inner height H (m).</summary>
        public float Height
        {
            get
            {
                Refresh();
                return _height;
            }
        }

        /// <summary>Largest inner radius (m).</summary>
        public float MaxRadius
        {
            get
            {
                Refresh();
                return LatheMath.MaxRadius(_radii);
            }
        }

        /// <inheritdoc />
        public Bounds LocalBounds
        {
            get
            {
                Refresh();
                float diameter = 2f * LatheMath.MaxRadius(_radii);
                return new Bounds(new Vector3(0f, 0.5f * _height, 0f), new Vector3(diameter, _height, diameter));
            }
        }

        /// <summary>Inner radius at height y above the floor (m).</summary>
        public float RadiusAt(float y)
        {
            Refresh();
            return LatheMath.RadiusAt(_radii, _height, y);
        }

        /// <inheritdoc />
        /// <remarks>A lathed container is open at the top only: a cup's mouth or a bottle's neck.</remarks>
        public int OpeningCount => 1;

        /// <inheritdoc />
        public ContainerOpening GetOpening(int index)
        {
            float height = Height;
            return ContainerOpening.Circle(new Vector3(0f, height, 0f), Vector3.up, Vector3.right, Vector3.forward,
                RadiusAt(height));
        }

        /// <summary>Packs the radii for the liquid shaders (see <see cref="LatheProfile.Pack"/>).</summary>
        public void PackProfile(out Vector4 radii0To3, out Vector4 radii4To7, out Vector4 radii8To11,
            out Vector4 radii12To15)
        {
            Refresh();
            radii0To3 = new Vector4(_radii[0], _radii[1], _radii[2], _radii[3]);
            radii4To7 = new Vector4(_radii[4], _radii[5], _radii[6], _radii[7]);
            radii8To11 = new Vector4(_radii[8], _radii[9], _radii[10], _radii[11]);
            radii12To15 = new Vector4(_radii[12], _radii[13], _radii[14], _radii[15]);
        }

        /// <summary>Copies the current radius samples (bottom to top) into <paramref name="destination"/>.</summary>
        public void CopyRadii(float[] destination)
        {
            Refresh();
            System.Array.Copy(_radii, destination, LatheProfile.SampleCount);
        }

        /// <inheritdoc />
        public float SignedDistanceToWall(Vector3 worldPosition, out Vector3 inwardNormal)
        {
            Refresh();
            WarnIfScaled();
            float distance = LatheMath.SignedDistance(ToLocal(worldPosition), _radii, _height, out Vector3 localNormal);
            inwardNormal = transform.rotation * localNormal;
            return distance;
        }

        /// <inheritdoc />
        public Vector3 ClosestPointInside(Vector3 worldPosition, float margin)
        {
            Refresh();
            WarnIfScaled();
            return ToWorld(LatheMath.ClosestPointInside(ToLocal(worldPosition), _radii, _height, margin));
        }

        /// <inheritdoc />
        /// <remarks>
        /// If <paramref name="random"/> is null the centre of the volume is returned and an error is logged once.
        /// </remarks>
        public Vector3 RandomPointInside(float margin, System.Random random)
        {
            Refresh();
            WarnIfScaled();
            if (random == null)
            {
                if (!_hasWarnedAboutRandom)
                {
                    Debug.LogError("LatheTankVolume.RandomPointInside needs a System.Random; returning the centre.",
                        this);
                    _hasWarnedAboutRandom = true;
                }

                return ToWorld(new Vector3(0f, 0.5f * _height, 0f));
            }

            return ToWorld(LatheMath.RandomPointInside(_radii, _height, margin, random));
        }

        /// <summary>Re-reads the profile if it was swapped or edited. Cheap when nothing changed.</summary>
        private void Refresh()
        {
            if (_hasCache && _profile == _cachedProfile && (_profile == null || _profile.Revision == _cachedRevision))
            {
                return;
            }

            _hasCache = true;
            _cachedProfile = _profile;
            if (_profile == null)
            {
                if (!_hasLoggedMissingProfile)
                {
                    Debug.LogError("LatheTankVolume has no Lathe Profile; using a 1 cm placeholder volume.", this);
                    _hasLoggedMissingProfile = true;
                }

                for (int i = 0; i < _radii.Length; i++)
                {
                    _radii[i] = 0.01f;
                }

                _height = 0.01f;
                return;
            }

            _cachedRevision = _profile.Revision;
            _profile.CopyRadii(_radii);
            _height = _profile.Height;
        }

        /// <summary>World → local using position and rotation only (scale is deliberately ignored).</summary>
        private Vector3 ToLocal(Vector3 worldPosition)
        {
            return Quaternion.Inverse(transform.rotation) * (worldPosition - transform.position);
        }

        /// <summary>Local → world using position and rotation only.</summary>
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
                    "LatheTankVolume ignores transform scale; change the container's size in its Lathe Profile and " +
                    "keep a uniform scale of 1 on the container and its parents.", this);
                _hasWarnedAboutScale = true;
            }
        }

        private void OnValidate()
        {
            // Force a re-read on the next query: the profile reference may have changed in the Inspector.
            _hasCache = false;
            _hasLoggedMissingProfile = false;
        }

        private void OnDrawGizmosSelected()
        {
            Refresh();
            // Rings at every profile sample, plus four vertical lines, in the container's frame (no scale).
            Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
            Gizmos.color = new Color(0.3f, 0.8f, 1f, 1f);
            const int segments = 24;
            int last = _radii.Length - 1;
            for (int i = 0; i <= last; i++)
            {
                float y = _height * i / last;
                float r = _radii[i];
                Vector3 previous = new Vector3(r, y, 0f);
                for (int s = 1; s <= segments; s++)
                {
                    float angle = 2f * Mathf.PI * s / segments;
                    Vector3 next = new Vector3(r * Mathf.Cos(angle), y, r * Mathf.Sin(angle));
                    Gizmos.DrawLine(previous, next);
                    previous = next;
                }
            }

            for (int quarter = 0; quarter < 4; quarter++)
            {
                float angle = 0.5f * Mathf.PI * quarter;
                Vector3 direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                for (int i = 0; i < last; i++)
                {
                    Gizmos.DrawLine(direction * _radii[i] + Vector3.up * (_height * i / last),
                        direction * _radii[i + 1] + Vector3.up * (_height * (i + 1) / last));
                }
            }

            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
