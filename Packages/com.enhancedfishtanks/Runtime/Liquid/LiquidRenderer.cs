using EnhancedFishtanks.Tank;
using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// Pushes this frame's container pose and liquid surface into the two liquid materials (surface and body).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Runs at execution order -50: after <see cref="LiquidSlosh"/> (-100) has placed the surface and before agents
    /// (default order) read anything. It reads the surface only through <see cref="IWaterSurface"/> and the
    /// container through its <see cref="BoxTankVolume"/>, both found once with <c>GetComponentInParent</c>.
    /// </para>
    /// <para>
    /// Each renderer gets its own material instance, cloned once in <c>Awake</c> and destroyed in
    /// <c>OnDestroy</c>. A MaterialPropertyBlock would make the renderers incompatible with the SRP Batcher, so it
    /// is deliberately not used. Property IDs are cached in static readonly fields, and every value is checked
    /// for NaN/∞ before it reaches the GPU; a bad value falls back to a level surface at the container centre.
    /// The liquid shaders draw nothing until this component has set the values, so the liquid is visible in Play
    /// mode only.
    /// </para>
    /// </remarks>
    [DefaultExecutionOrder(-50)]
    [DisallowMultipleComponent]
    public sealed class LiquidRenderer : MonoBehaviour
    {
        private static readonly int SurfacePointId = Shader.PropertyToID("_SurfacePoint");
        private static readonly int SurfaceNormalId = Shader.PropertyToID("_SurfaceNormal");
        private static readonly int WorldToContainerId = Shader.PropertyToID("_WorldToContainer");
        private static readonly int BoxHalfExtentsId = Shader.PropertyToID("_BoxHalfExtents");
        private static readonly int SurfaceSlopesId = Shader.PropertyToID("_SurfaceSlopes");
        private static readonly int WaterColorId = Shader.PropertyToID("_WaterColor");
        private static readonly int SurfaceColorId = Shader.PropertyToID("_SurfaceColor");
        private static readonly int AbsorptionId = Shader.PropertyToID("_Absorption");

        [Tooltip("Renderer that draws the free surface (EnhancedFishtanks/LiquidSurface, back faces).")]
        [SerializeField]
        private MeshRenderer _surfaceRenderer;

        [Tooltip("Renderer that draws the liquid body (EnhancedFishtanks/LiquidBody, front faces).")]
        [SerializeField]
        private MeshRenderer _bodyRenderer;

        private IWaterSurface _surface;
        private BoxTankVolume _box;
        private LiquidSlosh _slosh;
        private Material _surfaceMaterial;
        private Material _bodyMaterial;
        private bool _hasLoggedInvalidValue;

        // The preset (and its edit revision) last copied into the materials, to re-apply only on change.
        private LiquidPreset _appliedPreset;
        private int _appliedPresetRevision;

        /// <summary>The per-renderer material instance used for the surface (null before Awake).</summary>
        public Material SurfaceMaterial => _surfaceMaterial;

        /// <summary>The per-renderer material instance used for the body (null before Awake).</summary>
        public Material BodyMaterial => _bodyMaterial;

        private void Awake()
        {
            _surface = GetComponentInParent<IWaterSurface>();
            _box = GetComponentInParent<BoxTankVolume>();
            // Optional: supplies the liquid preset (colours, absorption). Without it the materials' own values stay.
            _slosh = GetComponentInParent<LiquidSlosh>();

            string missing = _surfaceRenderer == null ? "Surface Renderer"
                : _bodyRenderer == null ? "Body Renderer"
                : _surfaceRenderer.sharedMaterial == null ? "a material on the Surface Renderer"
                : _bodyRenderer.sharedMaterial == null ? "a material on the Body Renderer"
                : _surface == null ? "an IWaterSurface (e.g. LiquidSlosh) on this object or a parent"
                : _box == null ? "a BoxTankVolume on this object or a parent"
                : null;
            if (missing != null)
            {
                Debug.LogError($"LiquidRenderer is missing {missing}; the liquid will not be drawn.", this);
                enabled = false;
                return;
            }

            // One instance per renderer, so each tank has its own surface while staying SRP Batcher compatible.
            _surfaceMaterial = new Material(_surfaceRenderer.sharedMaterial) { name = _surfaceRenderer.sharedMaterial.name + " (Instance)" };
            _bodyMaterial = new Material(_bodyRenderer.sharedMaterial) { name = _bodyRenderer.sharedMaterial.name + " (Instance)" };
            _surfaceRenderer.sharedMaterial = _surfaceMaterial;
            _bodyRenderer.sharedMaterial = _bodyMaterial;
            ApplyPresetIfChanged();
        }

        /// <summary>
        /// Copies the liquid preset's colours and absorption into both material instances when the preset has
        /// been swapped or edited since the last copy. Non-finite values are skipped, never sent to the GPU.
        /// </summary>
        private void ApplyPresetIfChanged()
        {
            LiquidPreset preset = _slosh != null ? _slosh.Preset : null;
            if (preset == null || (preset == _appliedPreset && preset.Revision == _appliedPresetRevision))
            {
                return;
            }

            _appliedPreset = preset;
            _appliedPresetRevision = preset.Revision;

            Color water = preset.WaterColor;
            Color surface = preset.SurfaceColor;
            float absorption = preset.Absorption;
            if (!IsFinite(water) || !IsFinite(surface) || !float.IsFinite(absorption))
            {
                return;
            }

            ApplyLook(_surfaceMaterial, water, surface, absorption);
            ApplyLook(_bodyMaterial, water, surface, absorption);
        }

        private static void ApplyLook(Material material, Color water, Color surface, float absorption)
        {
            material.SetColor(WaterColorId, water);
            material.SetColor(SurfaceColorId, surface);
            material.SetFloat(AbsorptionId, absorption);
        }

        private static bool IsFinite(Color c)
        {
            return float.IsFinite(c.r) && float.IsFinite(c.g) && float.IsFinite(c.b) && float.IsFinite(c.a);
        }

        private void OnDestroy()
        {
            if (_surfaceMaterial != null)
            {
                Destroy(_surfaceMaterial);
            }

            if (_bodyMaterial != null)
            {
                Destroy(_bodyMaterial);
            }
        }

        private void Update()
        {
            // Cheap reference/integer comparison every frame; the materials are only touched on change.
            ApplyPresetIfChanged();

            Transform container = _box.transform;
            Vector3 containerPosition = container.position;
            Quaternion containerRotation = container.rotation;

            Plane plane = _surface.SurfacePlane;
            Vector3 normal = plane.normal;
            // Any point on the plane defines it; the one above the container centre is the natural choice.
            Vector3 point = plane.ClosestPointOnPlane(containerPosition);

            if (!MotionMath.IsFinite(normal) || normal.sqrMagnitude < 0.25f || !MotionMath.IsFinite(point) ||
                !MotionMath.IsFinite(containerPosition) || !IsFinite(containerRotation))
            {
                if (!_hasLoggedInvalidValue)
                {
                    Debug.LogWarning("LiquidRenderer received a non-finite surface or pose; drawing a level rest surface.",
                        this);
                    _hasLoggedInvalidValue = true;
                }

                // Rest state: level surface through the container centre (or the origin if even that is invalid).
                normal = Vector3.up;
                point = MotionMath.IsFinite(containerPosition) ? containerPosition : Vector3.zero;
                if (!MotionMath.IsFinite(containerPosition) || !IsFinite(containerRotation))
                {
                    containerPosition = point;
                    containerRotation = Quaternion.identity;
                }
            }

            // World -> container: undo the translation, then the rotation (no scale; see BoxTankVolume).
            Matrix4x4 worldToContainer = Matrix4x4.Rotate(Quaternion.Inverse(containerRotation)) *
                                         Matrix4x4.Translate(-containerPosition);
            Vector3 half = _box.HalfExtents;
            // w = 1 tells the shaders the values are set; until then they draw nothing.
            Vector4 halfExtents = new Vector4(half.x, half.y, half.z, 1f);
            Vector4 surfacePoint = point;
            Vector4 surfaceNormal = normal.normalized;

            // Slopes shape the curved first-mode surface around the mean plane. Without a LiquidSlosh (or with a
            // non-finite value) the surface is drawn flat.
            Vector4 slopes = Vector4.zero;
            if (_slosh != null && float.IsFinite(_slosh.SlopeX) && float.IsFinite(_slosh.SlopeZ))
            {
                slopes = new Vector4(_slosh.SlopeX, _slosh.SlopeZ, 0f, 0f);
            }

            Apply(_surfaceMaterial, surfacePoint, surfaceNormal, worldToContainer, halfExtents, slopes);
            Apply(_bodyMaterial, surfacePoint, surfaceNormal, worldToContainer, halfExtents, slopes);
        }

        private static void Apply(Material material, Vector4 surfacePoint, Vector4 surfaceNormal,
            Matrix4x4 worldToContainer, Vector4 halfExtents, Vector4 slopes)
        {
            material.SetVector(SurfacePointId, surfacePoint);
            material.SetVector(SurfaceNormalId, surfaceNormal);
            material.SetMatrix(WorldToContainerId, worldToContainer);
            material.SetVector(BoxHalfExtentsId, halfExtents);
            material.SetVector(SurfaceSlopesId, slopes);
        }

        private static bool IsFinite(Quaternion q)
        {
            return float.IsFinite(q.x) && float.IsFinite(q.y) && float.IsFinite(q.z) && float.IsFinite(q.w);
        }

        private void OnValidate()
        {
            // The two renderers must be different objects: one draws back faces, the other front faces.
            if (_surfaceRenderer != null && _surfaceRenderer == _bodyRenderer)
            {
                Debug.LogWarning("LiquidRenderer: Surface and Body renderers must be different renderers.", this);
                _bodyRenderer = null;
            }
        }
    }
}
