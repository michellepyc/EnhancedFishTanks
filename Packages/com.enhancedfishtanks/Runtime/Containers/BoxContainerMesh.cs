using System.Collections.Generic;
using EnhancedFishtanks.Tank;
using UnityEngine;
using UnityEngine.Rendering;

namespace EnhancedFishtanks.Containers
{
    /// <summary>
    /// Generates the two meshes a rectangular tank is drawn with: the closed liquid volume and the open-top glass
    /// shell around it, both sized from the tank's <see cref="BoxTankVolume"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The liquid mesh is the inner volume exactly: a closed box (top cap included), because the liquid shaders
    /// draw its front faces for the water body and its back faces for the free surface. The glass shell wraps it
    /// with walls and a floor <see cref="WallThickness"/> thick and an open top, so the liquid sits inset from the
    /// outside of the glass by one wall thickness.
    /// </para>
    /// <para>
    /// Meshes are not generated at runtime. The editor's "Bake Container Meshes" command calls
    /// <see cref="CreateLiquidMesh"/> and <see cref="CreateGlassMesh"/>, saves the results as mesh assets and
    /// assigns them to the filters referenced here, so a prefab works without any generation code running.
    /// Re-bake after changing the tank's inner size or the wall thickness.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxTankVolume))]
    public sealed class BoxContainerMesh : MonoBehaviour, IContainerMeshSource
    {
        /// <summary>Thinnest allowed glass wall (m). Thinner walls make the rim faces degenerate.</summary>
        public const float MinimumWallThickness = 0.0005f;

        [Tooltip("Glass wall and floor thickness, in metres.")]
        [SerializeField]
        private float _wallThickness = 0.006f;

        [Tooltip("Mesh filters that show the liquid volume (the surface and body renderers share one mesh).")]
        [SerializeField]
        private MeshFilter[] _liquidMeshFilters = new MeshFilter[0];

        [Tooltip("Mesh filter that shows the glass shell.")]
        [SerializeField]
        private MeshFilter _glassMeshFilter;

        [Tooltip("Optional trigger collider used for mouse picking; baking resizes it to the glass's outer size.")]
        [SerializeField]
        private BoxCollider _pickProxy;

        /// <summary>Glass wall and floor thickness, in metres.</summary>
        public float WallThickness
        {
            get => _wallThickness;
            set => _wallThickness = Mathf.Max(value, MinimumWallThickness);
        }

        /// <summary>Filters that receive the liquid mesh when baking.</summary>
        public IReadOnlyList<MeshFilter> LiquidMeshFilters => _liquidMeshFilters;

        /// <summary>Filter that receives the glass mesh when baking.</summary>
        public MeshFilter GlassMeshFilter => _glassMeshFilter;

        /// <summary>Pick collider resized by baking, or null.</summary>
        public BoxCollider PickProxy => _pickProxy;

        /// <summary>Inner size of the tank this component belongs to (from its <see cref="BoxTankVolume"/>).</summary>
        public Vector3 InnerSize => GetComponent<BoxTankVolume>().InnerSize;

        /// <summary>Outer size of the glass shell: inner size plus a wall on each side and the floor below.</summary>
        public Vector3 OuterSize => OuterSizeFor(InnerSize, _wallThickness);

        /// <summary>Centre of the glass shell's outer box in tank space (lower than the origin by half the floor).</summary>
        public Vector3 OuterCenter => new Vector3(0f, -0.5f * _wallThickness, 0f);

        /// <inheritdoc />
        public Mesh CreateLiquidMesh()
        {
            return CreateLiquidMesh(InnerSize);
        }

        /// <inheritdoc />
        public Mesh CreateGlassMesh()
        {
            return CreateGlassMesh(InnerSize, _wallThickness);
        }

        /// <summary>Outer size of a shell around <paramref name="innerSize"/> with walls <paramref name="wall"/> thick.</summary>
        public static Vector3 OuterSizeFor(Vector3 innerSize, float wall)
        {
            // Two walls across X and Z, one floor (the top is open).
            return innerSize + new Vector3(2f * wall, wall, 2f * wall);
        }

        /// <summary>
        /// A closed box mesh spanning the inner volume, centred on the origin, with outward normals, flat shading
        /// (4 vertices per face) and per-face UVs in metres.
        /// </summary>
        public static Mesh CreateLiquidMesh(Vector3 innerSize)
        {
            Vector3 h = 0.5f * innerSize;
            var builder = new QuadBuilder(6);

            // +X, −X, +Y (top cap), −Y, +Z, −Z: every face of the closed volume, normals pointing out.
            builder.AddBoxFace(Vector3.zero, h, Vector3.right);
            builder.AddBoxFace(Vector3.zero, h, Vector3.left);
            builder.AddBoxFace(Vector3.zero, h, Vector3.up);
            builder.AddBoxFace(Vector3.zero, h, Vector3.down);
            builder.AddBoxFace(Vector3.zero, h, Vector3.forward);
            builder.AddBoxFace(Vector3.zero, h, Vector3.back);

            return builder.ToMesh("LiquidVolume");
        }

        /// <summary>
        /// An open-top glass shell around the inner volume: outer walls and floor (normals out), inner walls and
        /// floor (normals in, towards the liquid), and a rim across the top of the walls. The shell is a closed
        /// solid, so transparent back-face culling shows both glass surfaces correctly.
        /// </summary>
        public static Mesh CreateGlassMesh(Vector3 innerSize, float wall)
        {
            wall = Mathf.Max(wall, MinimumWallThickness);
            Vector3 hi = 0.5f * innerSize;
            float top = hi.y;
            float outerBottom = -hi.y - wall;
            float ox = hi.x + wall;
            float oz = hi.z + wall;

            var builder = new QuadBuilder(14);

            // Outer skin: four walls from the outer floor to the rim, and the outer floor.
            builder.AddQuad(new Vector3(ox, outerBottom, -oz), new Vector3(ox, top, -oz),
                new Vector3(ox, top, oz), new Vector3(ox, outerBottom, oz), Vector3.right);
            builder.AddQuad(new Vector3(-ox, outerBottom, oz), new Vector3(-ox, top, oz),
                new Vector3(-ox, top, -oz), new Vector3(-ox, outerBottom, -oz), Vector3.left);
            builder.AddQuad(new Vector3(ox, outerBottom, oz), new Vector3(ox, top, oz),
                new Vector3(-ox, top, oz), new Vector3(-ox, outerBottom, oz), Vector3.forward);
            builder.AddQuad(new Vector3(-ox, outerBottom, -oz), new Vector3(-ox, top, -oz),
                new Vector3(ox, top, -oz), new Vector3(ox, outerBottom, -oz), Vector3.back);
            builder.AddQuad(new Vector3(-ox, outerBottom, -oz), new Vector3(ox, outerBottom, -oz),
                new Vector3(ox, outerBottom, oz), new Vector3(-ox, outerBottom, oz), Vector3.down);

            // Inner skin: the same five faces of the inner box, facing inwards (towards the liquid).
            builder.AddQuad(new Vector3(hi.x, -hi.y, hi.z), new Vector3(hi.x, top, hi.z),
                new Vector3(hi.x, top, -hi.z), new Vector3(hi.x, -hi.y, -hi.z), Vector3.left);
            builder.AddQuad(new Vector3(-hi.x, -hi.y, -hi.z), new Vector3(-hi.x, top, -hi.z),
                new Vector3(-hi.x, top, hi.z), new Vector3(-hi.x, -hi.y, hi.z), Vector3.right);
            builder.AddQuad(new Vector3(-hi.x, -hi.y, hi.z), new Vector3(-hi.x, top, hi.z),
                new Vector3(hi.x, top, hi.z), new Vector3(hi.x, -hi.y, hi.z), Vector3.back);
            builder.AddQuad(new Vector3(hi.x, -hi.y, -hi.z), new Vector3(hi.x, top, -hi.z),
                new Vector3(-hi.x, top, -hi.z), new Vector3(-hi.x, -hi.y, -hi.z), Vector3.forward);
            builder.AddQuad(new Vector3(-hi.x, -hi.y, hi.z), new Vector3(hi.x, -hi.y, hi.z),
                new Vector3(hi.x, -hi.y, -hi.z), new Vector3(-hi.x, -hi.y, -hi.z), Vector3.up);

            // Rim: four mitred trapezoids across the top of the walls, between the inner and outer rectangles.
            // Mitring (rather than overlapping strips) makes every rim edge coincide exactly with a full wall
            // edge, so the shell has no T-junctions that could show hairline cracks.
            builder.AddQuad(new Vector3(hi.x, top, -hi.z), new Vector3(hi.x, top, hi.z),
                new Vector3(ox, top, oz), new Vector3(ox, top, -oz), Vector3.up);
            builder.AddQuad(new Vector3(-hi.x, top, hi.z), new Vector3(-hi.x, top, -hi.z),
                new Vector3(-ox, top, -oz), new Vector3(-ox, top, oz), Vector3.up);
            builder.AddQuad(new Vector3(hi.x, top, hi.z), new Vector3(-hi.x, top, hi.z),
                new Vector3(-ox, top, oz), new Vector3(ox, top, oz), Vector3.up);
            builder.AddQuad(new Vector3(-hi.x, top, -hi.z), new Vector3(hi.x, top, -hi.z),
                new Vector3(ox, top, -oz), new Vector3(-ox, top, -oz), Vector3.up);

            return builder.ToMesh("GlassShell");
        }

        private void OnValidate()
        {
            // See MinimumWallThickness. Above 5 cm a "glass wall" would dwarf a small cup.
            _wallThickness = Mathf.Clamp(_wallThickness, MinimumWallThickness, 0.05f);
        }

        private void OnDrawGizmosSelected()
        {
            // Outer glass extent, in the tank's frame (position and rotation only, like the tank volume).
            Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
            Gizmos.color = new Color(0.8f, 0.9f, 1f, 0.6f);
            Gizmos.DrawWireCube(OuterCenter, OuterSize);
            Gizmos.matrix = Matrix4x4.identity;
        }

        /// <summary>
        /// Accumulates flat-shaded quads (two triangles, four unshared vertices each) with a given normal and
        /// planar UVs, then packs them into a <see cref="Mesh"/>. Used only while baking, never per frame.
        /// </summary>
        private sealed class QuadBuilder
        {
            private readonly List<Vector3> _vertices;
            private readonly List<Vector3> _normals;
            private readonly List<Vector2> _uvs;
            private readonly List<int> _triangles;

            public QuadBuilder(int quadCapacity)
            {
                _vertices = new List<Vector3>(quadCapacity * 4);
                _normals = new List<Vector3>(quadCapacity * 4);
                _uvs = new List<Vector2>(quadCapacity * 4);
                _triangles = new List<int>(quadCapacity * 6);
            }

            /// <summary>
            /// The face of the box (centre <paramref name="center"/>, half extents <paramref name="half"/>) whose
            /// outward normal is the axis direction <paramref name="normal"/>.
            /// </summary>
            public void AddBoxFace(Vector3 center, Vector3 half, Vector3 normal)
            {
                // Two in-plane axes u, v with u × v = normal, so the winding below faces along the normal.
                Vector3 u = Mathf.Abs(normal.y) > 0.5f ? Vector3.right : Vector3.up;
                Vector3 v = Vector3.Cross(normal, u);
                Vector3 faceCenter = center + Vector3.Scale(normal, half);
                Vector3 du = Vector3.Scale(u, half);
                Vector3 dv = Vector3.Scale(v, half);
                AddQuad(faceCenter - du - dv, faceCenter - du + dv, faceCenter + du + dv, faceCenter + du - dv,
                    normal);
            }

            /// <summary>
            /// Adds quad a-b-c-d. If its geometric winding does not face <paramref name="normal"/>, it is flipped,
            /// so callers only need to list the corners around the quad in either order.
            /// </summary>
            public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
            {
                // Unity treats clockwise triangles (seen from the front) as front faces, i.e. the front face
                // normal is (b − a) × (c − a) in its left-handed frame.
                Vector3 geometricNormal = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(geometricNormal, normal) < 0f)
                {
                    (b, d) = (d, b);
                }

                int start = _vertices.Count;
                _vertices.Add(a);
                _vertices.Add(b);
                _vertices.Add(c);
                _vertices.Add(d);

                // Planar UVs in metres: project onto the two axes that span the face.
                Vector3 axisU = Mathf.Abs(normal.x) > 0.5f ? Vector3.forward : Vector3.right;
                Vector3 axisV = Mathf.Abs(normal.y) > 0.5f ? Vector3.forward : Vector3.up;
                foreach (Vector3 corner in new[] { a, b, c, d })
                {
                    _normals.Add(normal);
                    _uvs.Add(new Vector2(Vector3.Dot(corner, axisU), Vector3.Dot(corner, axisV)));
                }

                _triangles.Add(start);
                _triangles.Add(start + 1);
                _triangles.Add(start + 2);
                _triangles.Add(start);
                _triangles.Add(start + 2);
                _triangles.Add(start + 3);
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt16 };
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
