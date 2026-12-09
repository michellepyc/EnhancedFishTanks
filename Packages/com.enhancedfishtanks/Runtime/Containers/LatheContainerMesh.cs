using System.Collections.Generic;
using EnhancedFishtanks.Tank;
using UnityEngine;
using UnityEngine.Rendering;

namespace EnhancedFishtanks.Containers
{
    /// <summary>
    /// Generates the two meshes a lathed container (cup, bottle) is drawn with, by revolving its
    /// <see cref="LatheProfile"/>: the closed liquid volume and the glass shell around it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The liquid mesh is the inner volume exactly, closed with a floor and a top cap, because the liquid shaders
    /// draw its front faces for the body and its back faces for the free surface. The glass shell is a closed solid
    /// between the inner profile and the profile pushed out by the glass thickness, with a floor of the same
    /// thickness and a rim ring at the top, so it is open at the top: a cup's mouth, a bottle's neck.
    /// </para>
    /// <para>
    /// Meshes are not generated at runtime: the editor's "Bake Container Meshes" command calls
    /// <see cref="CreateLiquidMesh()"/> and <see cref="CreateGlassMesh()"/>, saves the results as mesh assets and
    /// assigns them. Re-bake after editing the profile.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(LatheTankVolume))]
    public sealed class LatheContainerMesh : MonoBehaviour, IContainerMeshSource
    {
        /// <summary>Number of segments around the axis.</summary>
        public const int Segments = 48;

        [Tooltip("Mesh filters that show the liquid volume (the surface and body renderers share one mesh).")]
        [SerializeField]
        private MeshFilter[] _liquidMeshFilters = new MeshFilter[0];

        [Tooltip("Mesh filter that shows the glass shell.")]
        [SerializeField]
        private MeshFilter _glassMeshFilter;

        [Tooltip("Optional trigger collider used for mouse picking; baking resizes it to the glass's outer size.")]
        [SerializeField]
        private BoxCollider _pickProxy;

        /// <inheritdoc />
        public IReadOnlyList<MeshFilter> LiquidMeshFilters => _liquidMeshFilters;

        /// <inheritdoc />
        public MeshFilter GlassMeshFilter => _glassMeshFilter;

        /// <inheritdoc />
        public BoxCollider PickProxy => _pickProxy;

        private LatheProfile Profile => GetComponent<LatheTankVolume>().Profile;

        private float GlassThickness => Profile != null ? Profile.GlassThickness : 0.003f;

        /// <inheritdoc />
        public Vector3 OuterCenter
        {
            get
            {
                LatheTankVolume volume = GetComponent<LatheTankVolume>();
                return new Vector3(0f, 0.5f * (volume.Height - GlassThickness), 0f);
            }
        }

        /// <inheritdoc />
        public Vector3 OuterSize
        {
            get
            {
                LatheTankVolume volume = GetComponent<LatheTankVolume>();
                float diameter = 2f * (volume.MaxRadius + GlassThickness);
                return new Vector3(diameter, volume.Height + GlassThickness, diameter);
            }
        }

        /// <inheritdoc />
        public Mesh CreateLiquidMesh()
        {
            LatheTankVolume volume = GetComponent<LatheTankVolume>();
            var radii = new float[LatheProfile.SampleCount];
            volume.CopyRadii(radii);
            return CreateLiquidMesh(radii, volume.Height);
        }

        /// <inheritdoc />
        public Mesh CreateGlassMesh()
        {
            LatheTankVolume volume = GetComponent<LatheTankVolume>();
            var radii = new float[LatheProfile.SampleCount];
            volume.CopyRadii(radii);
            return CreateGlassMesh(radii, volume.Height, GlassThickness);
        }

        /// <summary>
        /// A closed mesh of the revolved inner profile: side wall through every sample ring, a floor at y = 0 and a
        /// top cap at y = H. Smooth side normals from the profile slope, flat caps, outward winding.
        /// </summary>
        public static Mesh CreateLiquidMesh(float[] radii, float height)
        {
            var builder = new LatheBuilder();
            int last = radii.Length - 1;
            int previousRing = -1;
            for (int i = 0; i <= last; i++)
            {
                int ring = builder.AddRing(radii[i], height * i / last, ProfileNormal(radii, height, i, 1f), height);
                if (previousRing >= 0)
                {
                    builder.BridgeRings(previousRing, ring);
                }

                previousRing = ring;
            }

            builder.AddCap(radii[0], 0f, Vector3.down, height);
            builder.AddCap(radii[last], height, Vector3.up, height);
            return builder.ToMesh("LatheLiquidVolume");
        }

        /// <summary>
        /// A closed glass solid around the inner profile, open at the top: outer wall at radius r + t from the
        /// outer floor (y = −t) to the top, inner wall along the profile (facing the liquid), outer and inner floors,
        /// and a rim ring across the top of the wall.
        /// </summary>
        public static Mesh CreateGlassMesh(float[] radii, float height, float thickness)
        {
            var builder = new LatheBuilder();
            int last = radii.Length - 1;

            // Outer wall: an extra ring at the outer floor, then every profile ring pushed out by the thickness.
            int previousRing = builder.AddRing(radii[0] + thickness, -thickness, new Vector2(1f, 0f), height);
            for (int i = 0; i <= last; i++)
            {
                int ring = builder.AddRing(radii[i] + thickness, height * i / last,
                    ProfileNormal(radii, height, i, 1f), height);
                builder.BridgeRings(previousRing, ring);
                previousRing = ring;
            }

            // Inner wall: the profile itself, facing the axis (towards the liquid).
            previousRing = -1;
            for (int i = 0; i <= last; i++)
            {
                int ring = builder.AddRing(radii[i], height * i / last, ProfileNormal(radii, height, i, -1f), height);
                if (previousRing >= 0)
                {
                    builder.BridgeRings(previousRing, ring);
                }

                previousRing = ring;
            }

            // Floors: outside facing down, inside facing up into the liquid.
            builder.AddCap(radii[0] + thickness, -thickness, Vector3.down, height);
            builder.AddCap(radii[0], 0f, Vector3.up, height);

            // Rim: flat ring across the top of the wall, facing up; the opening inside it stays open.
            int inner = builder.AddRing(radii[last], height, new Vector2(0f, 1f), height);
            int outer = builder.AddRing(radii[last] + thickness, height, new Vector2(0f, 1f), height);
            builder.BridgeRings(inner, outer);

            return builder.ToMesh("LatheGlassShell");
        }

        /// <summary>
        /// Unit normal of the profile curve at sample i in the (radial, vertical) plane, pointing outward
        /// (<paramref name="side"/> = 1) or inward (−1). From the profile tangent (Δr, Δy) by central differences:
        /// outward normal = (Δy, −Δr) normalized.
        /// </summary>
        private static Vector2 ProfileNormal(float[] radii, float height, int i, float side)
        {
            int last = radii.Length - 1;
            int below = Mathf.Max(i - 1, 0);
            int above = Mathf.Min(i + 1, last);
            float dr = radii[above] - radii[below];
            float dy = height * (above - below) / last;
            return new Vector2(dy, -dr).normalized * side;
        }

        private void OnDrawGizmosSelected()
        {
            // Outer glass extent, in the container's frame (position and rotation only).
            Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
            Gizmos.color = new Color(0.8f, 0.9f, 1f, 0.6f);
            Gizmos.DrawWireCube(OuterCenter, OuterSize);
            Gizmos.matrix = Matrix4x4.identity;
        }

        /// <summary>
        /// Accumulates revolved rings and triangles, flipping any triangle whose winding disagrees with its vertex
        /// normals, so the result always faces the intended way. Used only while baking, never per frame.
        /// </summary>
        private sealed class LatheBuilder
        {
            private readonly List<Vector3> _vertices = new List<Vector3>();
            private readonly List<Vector3> _normals = new List<Vector3>();
            private readonly List<Vector2> _uvs = new List<Vector2>();
            private readonly List<int> _triangles = new List<int>();

            /// <summary>
            /// Adds a ring of <see cref="Segments"/> + 1 vertices (the last duplicates the first for the UV seam) at
            /// radius r and height y, with the given (radial, vertical) normal revolved around. Returns the index of
            /// its first vertex.
            /// </summary>
            public int AddRing(float radius, float y, Vector2 profileNormal, float height)
            {
                int start = _vertices.Count;
                for (int s = 0; s <= Segments; s++)
                {
                    float angle = 2f * Mathf.PI * s / Segments;
                    float cos = Mathf.Cos(angle);
                    float sin = Mathf.Sin(angle);
                    _vertices.Add(new Vector3(radius * cos, y, radius * sin));
                    _normals.Add(new Vector3(profileNormal.x * cos, profileNormal.y, profileNormal.x * sin));
                    _uvs.Add(new Vector2((float)s / Segments, Mathf.Clamp01(y / Mathf.Max(height, 1e-4f))));
                }

                return start;
            }

            /// <summary>Connects two rings with a band of quads.</summary>
            public void BridgeRings(int ringA, int ringB)
            {
                for (int s = 0; s < Segments; s++)
                {
                    AddTriangle(ringA + s, ringB + s, ringB + s + 1);
                    AddTriangle(ringA + s, ringB + s + 1, ringA + s + 1);
                }
            }

            /// <summary>A flat disc of radius r at height y facing <paramref name="normal"/> (up or down).</summary>
            public void AddCap(float radius, float y, Vector3 normal, float height)
            {
                int centre = _vertices.Count;
                _vertices.Add(new Vector3(0f, y, 0f));
                _normals.Add(normal);
                _uvs.Add(new Vector2(0.5f, 0.5f));
                int ring = _vertices.Count;
                for (int s = 0; s <= Segments; s++)
                {
                    float angle = 2f * Mathf.PI * s / Segments;
                    _vertices.Add(new Vector3(radius * Mathf.Cos(angle), y, radius * Mathf.Sin(angle)));
                    _normals.Add(normal);
                    _uvs.Add(new Vector2(0.5f + 0.5f * Mathf.Cos(angle), 0.5f + 0.5f * Mathf.Sin(angle)));
                }

                for (int s = 0; s < Segments; s++)
                {
                    AddTriangle(centre, ring + s, ring + s + 1);
                }
            }

            private void AddTriangle(int a, int b, int c)
            {
                // Unity's front face has (b − a) × (c − a) pointing out of it; flip to agree with the vertex normals.
                Vector3 winding = Vector3.Cross(_vertices[b] - _vertices[a], _vertices[c] - _vertices[a]);
                Vector3 intended = _normals[a] + _normals[b] + _normals[c];
                if (Vector3.Dot(winding, intended) < 0f)
                {
                    (b, c) = (c, b);
                }

                _triangles.Add(a);
                _triangles.Add(b);
                _triangles.Add(c);
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh
                {
                    name = name,
                    indexFormat = _vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
                };
                mesh.SetVertices(_vertices);
                mesh.SetNormals(_normals);
                mesh.SetUVs(0, _uvs);
                mesh.SetTriangles(_triangles, 0);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                return mesh;
            }
        }
    }
}
