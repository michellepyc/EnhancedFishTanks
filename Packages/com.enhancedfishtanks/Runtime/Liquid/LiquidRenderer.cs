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
    /// container through its <see cref="BoxTankVolume"/> or <see cref="LatheTankVolume"/>, all found once with
    /// <c>GetComponentInParent</c>. Box and lathe containers share the same two shaders; a container-type property
    /// switches the inside test and exit distance (a uniform branch, so no extra shader variants).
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
        private static readonly int ContainerTypeId = Shader.PropertyToID("_ContainerType");
        private static readonly int LatheHeightId = Shader.PropertyToID("_LatheHeight");
        private static readonly int LatheProfile0Id = Shader.PropertyToID("_LatheProfile0");
        private static readonly int LatheProfile1Id = Shader.PropertyToID("_LatheProfile1");
        private static readonly int LatheProfile2Id = Shader.PropertyToID("_LatheProfile2");
        private static readonly int LatheProfile3Id = Shader.PropertyToID("_LatheProfile3");
        private static readonly int ModesXId = Shader.PropertyToID("_ModesX");
        private static readonly int ModesZId = Shader.PropertyToID("_ModesZ");
        private static readonly int EvenModesId = Shader.PropertyToID("_EvenModes");
        private static readonly int LiquidBottomId = Shader.PropertyToID("_LiquidBottom");
        private static readonly int RippleId = Shader.PropertyToID("_Ripple");
        private static readonly int SurfaceFrameId = Shader.PropertyToID("_SurfaceFrame");
        private static readonly int SurfaceCentreId = Shader.PropertyToID("_SurfaceCentre");
        private static readonly int ContainerCentreId = Shader.PropertyToID("_ContainerCentre");
        private static readonly int LiquidVeilId = Shader.PropertyToID("_LiquidVeil");
        private static readonly int FoamColorId = Shader.PropertyToID("_FoamColor");
        private static readonly int AbsorptionTintId = Shader.PropertyToID("_AbsorptionTint");
        private static readonly int FoamParamsId = Shader.PropertyToID("_FoamParams");

        // Foam whipped up by shaking appears within about this time (s); it dies down over the preset's lifetime.
        private const float FoamAttackTime = 0.05f;

        // Foam added by each bubble popping at the surface (a steady 60/s fizz keeps a soda's head topped up).
        private const float FoamPerPoppedBubble = 0.003f;

        // Without a preset: no resting foam, water-like lifetime and head.
        private const float DefaultFoamLifetime = 1.2f;
        private const float DefaultFoamHeadThickness = 0.002f;

        // The ripple clock wraps after this many seconds, so sin(k·x − ω·t) keeps its precision in single floats.
        private const float RippleClockPeriod = 600f;
        private static readonly int WaterColorId = Shader.PropertyToID("_WaterColor");
        private static readonly int SurfaceColorId = Shader.PropertyToID("_SurfaceColor");
        private static readonly int AbsorptionId = Shader.PropertyToID("_Absorption");

        [Tooltip("Renderer that draws the free surface (EnhancedFishtanks/LiquidSurface, back faces).")]
        [SerializeField]
        private MeshRenderer _surfaceRenderer;

        [Tooltip("Renderer that draws the liquid body (EnhancedFishtanks/LiquidBody, front faces).")]
        [SerializeField]
        private MeshRenderer _bodyRenderer;

        [Tooltip("Optional: the container's glass (EnhancedFishtanks/Glass). It gets its own material instance so " +
                 "glass seen through the liquid can be veiled by it.")]
        [SerializeField]
        private MeshRenderer _glassRenderer;

        private IWaterSurface _surface;
        // The container: exactly one of these is set.
        private BoxTankVolume _box;
        private LatheTankVolume _lathe;
        private LiquidSlosh _slosh;
        private ITankMotionSource _motion;
        private LiquidBubbles _bubbles;
        private Material _surfaceMaterial;
        private Material _bodyMaterial;
        private Material _glassMaterial;
        private bool _hasLoggedInvalidValue;

        // Cosmetic foam: the smoothed amount (0–1) and the decaying burst left by the last landings.
        private float _foam;
        private float _foamBurst;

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
            ITankVolume volume = GetComponentInParent<ITankVolume>();
            _box = volume as BoxTankVolume;
            _lathe = volume as LatheTankVolume;
            // Optional: supplies the liquid preset (colours, absorption). Without it the materials' own values stay.
            _slosh = GetComponentInParent<LiquidSlosh>();
            // Optional: the tank's agitation drives the cosmetic ripples. Without it they stay at their idle level.
            _motion = GetComponentInParent<ITankMotionSource>();
            // Optional: bubbles popping at the surface feed the foam.
            _bubbles = _slosh != null ? _slosh.GetComponentInChildren<LiquidBubbles>() : null;

            string missing = _surfaceRenderer == null ? "Surface Renderer"
                : _bodyRenderer == null ? "Body Renderer"
                : _surfaceRenderer.sharedMaterial == null ? "a material on the Surface Renderer"
                : _bodyRenderer.sharedMaterial == null ? "a material on the Body Renderer"
                : _surface == null ? "an IWaterSurface (e.g. LiquidSlosh) on this object or a parent"
                : _box == null && _lathe == null ? "a BoxTankVolume or LatheTankVolume on this object or a parent"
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
            if (_glassRenderer != null && _glassRenderer.sharedMaterial != null)
            {
                _glassMaterial = new Material(_glassRenderer.sharedMaterial) { name = _glassRenderer.sharedMaterial.name + " (Instance)" };
                _glassRenderer.sharedMaterial = _glassMaterial;
            }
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

            Color foam = preset.FoamColor;
            if (IsFinite(foam))
            {
                _surfaceMaterial.SetColor(FoamColorId, foam);
                _bodyMaterial.SetColor(FoamColorId, foam);
            }

            Vector3 perChannel = preset.AbsorptionPerChannel;
            var tint = new Vector4(perChannel.x, perChannel.y, perChannel.z, preset.ThicknessDarkening);
            if (MotionMath.IsFinite(tint))
            {
                _surfaceMaterial.SetVector(AbsorptionTintId, tint);
                _bodyMaterial.SetVector(AbsorptionTintId, tint);
            }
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

        /// <summary>Current foam amount (0–1) sent to the shaders.</summary>
        public float FoamAmount => _foam;

        private void OnEnable()
        {
            if (_slosh != null)
            {
                _slosh.Landed += HandleLanded;
            }

            if (_bubbles != null)
            {
                _bubbles.BubblesPopped += HandleBubblesPopped;
            }
        }

        private void OnDisable()
        {
            if (_slosh != null)
            {
                _slosh.Landed -= HandleLanded;
            }

            if (_bubbles != null)
            {
                _bubbles.BubblesPopped -= HandleBubblesPopped;
            }
        }

        private void HandleBubblesPopped(LiquidBubbles bubbles, int count)
        {
            _foamBurst = Mathf.Clamp01(_foamBurst + count * FoamPerPoppedBubble);
        }

        private void HandleLanded(LiquidSlosh slosh, float impactSpeed)
        {
            _foamBurst = Mathf.Clamp01(_foamBurst + LiquidEffectsMath.LandingFoam(impactSpeed));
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

            if (_glassMaterial != null)
            {
                Destroy(_glassMaterial);
            }
        }

        private void Update()
        {
            // Cheap reference/integer comparison every frame; the materials are only touched on change.
            ApplyPresetIfChanged();

            Transform container = _lathe != null ? _lathe.transform : _box.transform;
            Vector3 containerPosition = container.position;
            Quaternion containerRotation = container.rotation;

            // With a LiquidSlosh the shaders draw its modal surface about the level rest plane through the fill
            // point. Any other IWaterSurface is drawn as its (flat) plane.
            Vector3 normal;
            Vector3 point;
            Vector4 modesX = Vector4.zero;
            Vector4 modesZ = Vector4.zero;
            Vector4 evenModes = Vector4.zero;
            // w = 0: the liquid rests on the floor and the shaders ignore the underside plane.
            Vector4 liquidBottom = Vector4.zero;
            // The free surface's frame (axis X, half-widths) and centre; a flat IWaterSurface has no modes to place.
            Vector4 surfaceFrame = new Vector4(1f, 0f, 1f, 1f);
            Vector4 surfaceCentre = Vector4.zero;
            if (_slosh != null)
            {
                normal = Vector3.up;
                point = _slosh.SurfacePoint;
                surfaceFrame = _slosh.SurfaceFrame;
                surfaceCentre = _slosh.SurfaceCentre;
                modesX = _slosh.ModeAmplitudesX;
                modesZ = _slosh.ModeAmplitudesZ;
                evenModes = _slosh.EvenModeAmplitudes;
                Vector3 bottom = _slosh.BottomPoint;
                if (_slosh.LiftGap > 0f && MotionMath.IsFinite(bottom))
                {
                    liquidBottom = new Vector4(bottom.x, bottom.y, bottom.z, 1f);
                }
            }
            else
            {
                Plane plane = _surface.SurfacePlane;
                normal = plane.normal;
                // Any point on the plane defines it; the one above the container centre is the natural choice.
                point = plane.ClosestPointOnPlane(containerPosition);
            }

            if (!MotionMath.IsFinite(modesX) || !MotionMath.IsFinite(modesZ) || !MotionMath.IsFinite(evenModes) ||
                !MotionMath.IsFinite(surfaceFrame) || !MotionMath.IsFinite(surfaceCentre))
            {
                // A bad mode amplitude must never reach the GPU; draw the rest plane instead.
                modesX = Vector4.zero;
                modesZ = Vector4.zero;
                evenModes = Vector4.zero;
                surfaceFrame = new Vector4(1f, 0f, 1f, 1f);
                surfaceCentre = Vector4.zero;
            }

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
            // w = 1 tells the shaders the values are set; until then they draw nothing. A lathe sends its bounding
            // cylinder (R_max, H/2, R_max) here, plus its packed profile below.
            Vector4 halfExtents;
            if (_lathe != null)
            {
                float radius = _lathe.MaxRadius;
                halfExtents = new Vector4(radius, 0.5f * _lathe.Height, radius, 1f);
            }
            else
            {
                Vector3 half = _box.HalfExtents;
                halfExtents = new Vector4(half.x, half.y, half.z, 1f);
            }
            Vector4 surfacePoint = point;
            Vector4 surfaceNormal = normal.normalized;

            Apply(_surfaceMaterial, surfacePoint, surfaceNormal, worldToContainer, halfExtents, modesX, modesZ);
            Apply(_bodyMaterial, surfacePoint, surfaceNormal, worldToContainer, halfExtents, modesX, modesZ);
            ApplyContainerShape(_surfaceMaterial);
            ApplyContainerShape(_bodyMaterial);
            _surfaceMaterial.SetVector(EvenModesId, evenModes);
            _bodyMaterial.SetVector(EvenModesId, evenModes);
            _surfaceMaterial.SetVector(LiquidBottomId, liquidBottom);
            _bodyMaterial.SetVector(LiquidBottomId, liquidBottom);

            _surfaceMaterial.SetVector(SurfaceFrameId, surfaceFrame);
            _bodyMaterial.SetVector(SurfaceFrameId, surfaceFrame);
            _surfaceMaterial.SetVector(SurfaceCentreId, surfaceCentre);
            _bodyMaterial.SetVector(SurfaceCentreId, surfaceCentre);

            if (_glassMaterial != null)
            {
                ApplyGlassVeil(worldToContainer, point.y);
            }

            Vector4 ripple = RippleUniform();
            _surfaceMaterial.SetVector(RippleId, ripple);
            _bodyMaterial.SetVector(RippleId, ripple);

            Vector4 foamParams = FoamUniform(ripple.w);
            _surfaceMaterial.SetVector(FoamParamsId, foamParams);
            _bodyMaterial.SetVector(FoamParamsId, foamParams);
        }

        /// <summary>
        /// Cosmetic ripples for this frame: xyz = the three amplitudes (preset strength × agitation × viscosity, see
        /// <see cref="LiquidEffectsMath.RippleAmplitudes"/>), w = the wrapped ripple clock. Zero amplitudes without a
        /// slosh (no viscosity to judge by) or for non-finite input.
        /// </summary>
        private Vector4 RippleUniform()
        {
            Vector3 amplitudes = Vector3.zero;
            if (_slosh != null)
            {
                float strength = _slosh.Preset != null ? _slosh.Preset.RippleStrength : 1f;
                float level = _motion != null ? LiquidEffectsMath.AgitationLevel(_motion.Agitation) : 0f;
                amplitudes = LiquidEffectsMath.RippleAmplitudes(strength, level, _slosh.KinematicViscosity);
            }

            if (!MotionMath.IsFinite(amplitudes))
            {
                amplitudes = Vector3.zero;
            }

            return new Vector4(amplitudes.x, amplitudes.y, amplitudes.z, Mathf.Repeat(Time.time, RippleClockPeriod));
        }

        /// <summary>
        /// Advances the foam amount and returns the foam uniform: x = amount (0–1), y = width of the foam band at the
        /// walls (m), z = thickness of the foam head and meniscus seen through the glass (m), w = the noise clock.
        /// </summary>
        /// <remarks>
        /// The amount tends to <see cref="LiquidEffectsMath.FoamTarget"/> plus any landing burst, rising within
        /// <see cref="FoamAttackTime"/> and falling over the preset's foam lifetime; the burst itself fades over the
        /// same lifetime. Paused frames (zero time step) leave it unchanged.
        /// </remarks>
        private Vector4 FoamUniform(float clock)
        {
            LiquidPreset preset = _slosh != null ? _slosh.Preset : null;
            float restFoam = preset != null ? preset.RestFoam : 0f;
            float lifetime = preset != null ? preset.FoamLifetime : DefaultFoamLifetime;
            float headThickness = preset != null ? preset.FoamHeadThickness : DefaultFoamHeadThickness;

            float deltaTime = Time.deltaTime;
            if (deltaTime > 0f)
            {
                float level = _motion != null ? LiquidEffectsMath.AgitationLevel(_motion.Agitation) : 0f;
                _foamBurst *= Mathf.Exp(-deltaTime / lifetime);
                float target = Mathf.Clamp01(LiquidEffectsMath.FoamTarget(restFoam, level) + _foamBurst);
                _foam = MotionMath.Envelope(_foam, target, deltaTime, FoamAttackTime, lifetime);
            }

            if (!float.IsFinite(_foam) || !float.IsFinite(_foamBurst))
            {
                _foam = 0f;
                _foamBurst = 0f;
            }

            float halfWidth = _lathe != null ? _lathe.MaxRadius : Mathf.Min(_box.HalfExtents.x, _box.HalfExtents.z);
            float bandWidth = LiquidEffectsMath.FoamBandWidth(_foam, halfWidth);
            float head = LiquidEffectsMath.MeniscusWidth + headThickness * _foam;
            return new Vector4(_foam, bandWidth, head, clock);
        }

        /// <summary>
        /// Tells the glass where the liquid is: the container frame (to tell inner from outer glass), the inner
        /// volume's centre, the rest surface height, and the liquid's opacity across the container's mean width
        /// W, 1 − mean(exp(−σ·tint·W)) × maximum opacity (the same estimate the liquid's shadow uses).
        /// </summary>
        private void ApplyGlassVeil(Matrix4x4 worldToContainer, float surfaceHeight)
        {
            Vector4 halfExtents = _bodyMaterial.GetVector(BoxHalfExtentsId);
            float width = halfExtents.x + halfExtents.z;
            float sigma = _bodyMaterial.GetFloat(AbsorptionId);
            Vector4 tint = _bodyMaterial.GetVector(AbsorptionTintId);
            float maximum = _bodyMaterial.GetColor(WaterColorId).a;
            float transmitted = (Mathf.Exp(-sigma * tint.x * width) + Mathf.Exp(-sigma * tint.y * width) +
                                 Mathf.Exp(-sigma * tint.z * width)) / 3f;
            float opacity = Mathf.Clamp01((1f - transmitted) * maximum);
            // A lathe's inner volume is centred half-way up its axis; a box's on its origin.
            Vector4 centre = _lathe != null ? new Vector4(0f, 0.5f * _lathe.Height, 0f, 1f) : new Vector4(0f, 0f, 0f, 1f);
            var veil = new Vector4(surfaceHeight, opacity, 0f, 0f);
            if (!MotionMath.IsFinite(veil))
            {
                veil = Vector4.zero;
            }

            _glassMaterial.SetMatrix(WorldToContainerId, worldToContainer);
            _glassMaterial.SetVector(ContainerCentreId, centre);
            _glassMaterial.SetVector(LiquidVeilId, veil);
        }

        /// <summary>Container type and, for a lathe, its height and packed radius profile.</summary>
        private void ApplyContainerShape(Material material)
        {
            if (_lathe == null)
            {
                material.SetFloat(ContainerTypeId, 0f);
                return;
            }

            _lathe.PackProfile(out Vector4 p0, out Vector4 p1, out Vector4 p2, out Vector4 p3);
            material.SetFloat(ContainerTypeId, 1f);
            material.SetFloat(LatheHeightId, _lathe.Height);
            material.SetVector(LatheProfile0Id, p0);
            material.SetVector(LatheProfile1Id, p1);
            material.SetVector(LatheProfile2Id, p2);
            material.SetVector(LatheProfile3Id, p3);
        }

        private static void Apply(Material material, Vector4 surfacePoint, Vector4 surfaceNormal,
            Matrix4x4 worldToContainer, Vector4 halfExtents, Vector4 modesX, Vector4 modesZ)
        {
            material.SetVector(SurfacePointId, surfacePoint);
            material.SetVector(SurfaceNormalId, surfaceNormal);
            material.SetMatrix(WorldToContainerId, worldToContainer);
            material.SetVector(BoxHalfExtentsId, halfExtents);
            material.SetVector(ModesXId, modesX);
            material.SetVector(ModesZId, modesZ);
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
