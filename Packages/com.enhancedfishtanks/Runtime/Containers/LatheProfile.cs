using UnityEngine;

namespace EnhancedFishtanks.Containers
{
    /// <summary>
    /// The shape of a lathed container (cup, bottle): the inner radius at 16 equally spaced heights from the floor
    /// to the top, revolved about the vertical axis, plus the glass thickness.
    /// </summary>
    /// <remarks>
    /// One asset drives everything about a lathed container: <c>LatheTankVolume</c> uses it for the walls agents
    /// avoid, <c>LatheContainerMesh</c> revolves it into the liquid and glass meshes, the liquid shaders receive it
    /// packed into four float4 values (16 radii, no arrays, so the SRP Batcher stays compatible), and the slosh
    /// model takes its largest radius. Radii are inner (liquid) radii; the glass is built outside them.
    /// </remarks>
    [CreateAssetMenu(fileName = "LatheProfile", menuName = "Enhanced Fishtanks/Lathe Profile")]
    public sealed class LatheProfile : ScriptableObject
    {
        /// <summary>Number of radius samples (fixed: four float4 shader properties).</summary>
        public const int SampleCount = 16;

        [Tooltip("Inner radius (m) at 16 equally spaced heights, from the floor (first) to the top (last).")]
        [SerializeField]
        private float[] _radii = DefaultRadii();

        [Tooltip("Inner height H of the container, floor to top, in metres.")]
        [SerializeField]
        private float _height = 0.1f;

        [Tooltip("Glass wall and floor thickness, in metres.")]
        [SerializeField]
        private float _glassThickness = 0.003f;

        /// <summary>Inner height H (m).</summary>
        public float Height => _height;

        /// <summary>Glass wall and floor thickness (m).</summary>
        public float GlassThickness => _glassThickness;

        /// <summary>Largest inner radius (m).</summary>
        public float MaxRadius => LatheMath.MaxRadius(_radii);

        /// <summary>
        /// Increases every time the profile is edited in the Inspector, so components that cache it can refresh.
        /// </summary>
        public int Revision { get; private set; }

        /// <summary>Inner radius at height y above the floor (m), linearly interpolated.</summary>
        public float RadiusAt(float y)
        {
            return LatheMath.RadiusAt(_radii, _height, y);
        }

        /// <summary>Copies the radius samples into <paramref name="destination"/> (length <see cref="SampleCount"/>).</summary>
        public void CopyRadii(float[] destination)
        {
            System.Array.Copy(_radii, destination, SampleCount);
        }

        /// <summary>
        /// Sets the shape. <paramref name="radii"/> must hold <see cref="SampleCount"/> values (bottom to top); every
        /// value is clamped like the Inspector would.
        /// </summary>
        public void SetShape(float[] radii, float height, float glassThickness)
        {
            System.Array.Copy(radii, _radii, SampleCount);
            _height = height;
            _glassThickness = glassThickness;
            Validate();
        }

        /// <summary>Packs the 16 radii into four vectors for the liquid shaders (radius i → vector i/4, component i%4).</summary>
        public void Pack(out Vector4 radii0To3, out Vector4 radii4To7, out Vector4 radii8To11, out Vector4 radii12To15)
        {
            radii0To3 = new Vector4(_radii[0], _radii[1], _radii[2], _radii[3]);
            radii4To7 = new Vector4(_radii[4], _radii[5], _radii[6], _radii[7]);
            radii8To11 = new Vector4(_radii[8], _radii[9], _radii[10], _radii[11]);
            radii12To15 = new Vector4(_radii[12], _radii[13], _radii[14], _radii[15]);
        }

        private void OnValidate()
        {
            Validate();
        }

        private void Validate()
        {
            // The shaders and meshes rely on exactly 16 samples.
            if (_radii == null || _radii.Length != SampleCount)
            {
                float[] resized = DefaultRadii();
                if (_radii != null)
                {
                    System.Array.Copy(_radii, resized, Mathf.Min(_radii.Length, SampleCount));
                }

                _radii = resized;
            }

            for (int i = 0; i < SampleCount; i++)
            {
                // At least 1 mm so normals stay defined; at most 1 m, far beyond any cup or bottle.
                _radii[i] = Mathf.Clamp(_radii[i], LatheMath.MinimumRadius, 1f);
            }

            // 1 cm .. 2 m: shorter breaks the slosh model's depth clamp, taller is no longer a hand-held container.
            _height = Mathf.Clamp(_height, 0.01f, 2f);
            // 0.5 mm .. 2 cm of glass.
            _glassThickness = Mathf.Clamp(_glassThickness, 0.0005f, 0.02f);
            Revision++;
        }

        private static float[] DefaultRadii()
        {
            // A straight 4 cm-radius cup.
            var radii = new float[SampleCount];
            for (int i = 0; i < SampleCount; i++)
            {
                radii[i] = 0.04f;
            }

            return radii;
        }
    }
}
