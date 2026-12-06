using System;
using EnhancedFishtanks.Tank;
using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// Owns the liquid's free surface for one tank and publishes it as an <see cref="IWaterSurface"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every frame (execution order -100, after the tank's motion has been measured) this component places the
    /// mean surface plane: at the configured fill level between the container's lowest and highest points, with
    /// its normal straight up, so the liquid stays world-level however the tank is rotated. The renderer (-50)
    /// draws that plane and agents read it through <see cref="IWaterSurface"/>.
    /// </para>
    /// <para>
    /// Fill level is measured along world up: the surface height is min + FillLevel01·(max − min), where min and
    /// max are the container's lowest and highest points. This is not volume-preserving when the tank is tilted
    /// (it is exact for a box at 50 % by symmetry); see the write-up's limitations section.
    /// </para>
    /// </remarks>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxTankVolume))]
    public sealed class LiquidSlosh : MonoBehaviour, IWaterSurface
    {
        [Tooltip("How full the tank is, from 0 (empty) to 1 (full), measured along world up.")]
        [SerializeField]
        [Range(0f, 1f)]
        private float _fillLevel01 = 0.8f;

        private BoxTankVolume _box;
        private bool _hasLoggedMissingVolume;

        /// <inheritdoc />
        public Plane SurfacePlane { get; private set; } = new Plane(Vector3.up, 0f);

        /// <summary>A point on the mean surface: above the container centre, at the fill height (world space).</summary>
        public Vector3 SurfacePoint { get; private set; }

        /// <summary>Unit normal of the mean surface, pointing out of the liquid (world space).</summary>
        public Vector3 SurfaceNormal => SurfacePlane.normal;

        /// <inheritdoc />
        public float FillLevel01
        {
            get => _fillLevel01;
            set => _fillLevel01 = Mathf.Clamp01(value);
        }

        /// <inheritdoc />
        public event Action<IWaterSurface> SurfaceUpdated;

        /// <inheritdoc />
        public float SignedDepth(Vector3 worldPosition)
        {
            // GetDistanceToPoint is positive on the normal's side (above the liquid); depth is the opposite.
            return -SurfacePlane.GetDistanceToPoint(worldPosition);
        }

        /// <summary>
        /// Puts the surface back at rest and recomputes it from the tank's current pose. Call after teleporting
        /// the tank.
        /// </summary>
        public void ResetSlosh()
        {
            if (_box != null)
            {
                UpdateSurface();
            }
        }

        private void Awake()
        {
            _box = GetComponent<BoxTankVolume>();
            if (_box == null)
            {
                if (!_hasLoggedMissingVolume)
                {
                    Debug.LogError("LiquidSlosh needs a BoxTankVolume on the same GameObject.", this);
                    _hasLoggedMissingVolume = true;
                }

                enabled = false;
                return;
            }

            // Valid from the first frame, before any Update has run.
            UpdateSurface();
        }

        private void Update()
        {
            UpdateSurface();
            SurfaceUpdated?.Invoke(this);
        }

        private void UpdateSurface()
        {
            Vector3 center = _box.transform.position;
            float verticalHalfExtent = VolumeMath.BoxVerticalHalfExtent(_box.transform.rotation, _box.HalfExtents);

            // P = container centre horizontally, at min + fill·(max − min) vertically.
            float height = VolumeMath.FillHeight(center.y, verticalHalfExtent, _fillLevel01);
            Vector3 point = new Vector3(center.x, height, center.z);
            Vector3 normal = Vector3.up;

            if (!MotionMath.IsFinite(point))
            {
                // A non-finite tank pose must not propagate; keep the last valid surface.
                return;
            }

            SurfacePoint = point;
            SurfacePlane = new Plane(normal, point);
        }

        private void OnValidate()
        {
            // Fill is a fraction of the container's height range.
            _fillLevel01 = Mathf.Clamp01(_fillLevel01);
        }

        private void OnDrawGizmosSelected()
        {
            BoxTankVolume box = _box != null ? _box : GetComponent<BoxTankVolume>();
            if (box == null)
            {
                return;
            }

            Vector3 center = box.transform.position;
            float verticalHalfExtent = VolumeMath.BoxVerticalHalfExtent(box.transform.rotation, box.HalfExtents);
            Vector3 point = Application.isPlaying
                ? SurfacePoint
                : new Vector3(center.x, VolumeMath.FillHeight(center.y, verticalHalfExtent, _fillLevel01), center.z);

            // Cyan: the mean surface as a square sized to the tank's footprint; white sphere: the fill point.
            float size = 2f * Mathf.Max(box.HalfExtents.x, box.HalfExtents.z);
            Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.8f);
            Vector3 normal = Application.isPlaying ? SurfaceNormal : Vector3.up;
            Gizmos.matrix = Matrix4x4.TRS(point, Quaternion.FromToRotation(Vector3.up, normal), Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(size, 0f, size));
            Gizmos.matrix = Matrix4x4.identity;
            Gizmos.color = Color.white;
            Gizmos.DrawWireSphere(point, 0.015f);
        }
    }
}
