using System.Collections.Generic;
using EnhancedFishtanks.Tank;
using UnityEngine;
using UnityEngine.Rendering;

namespace EnhancedFishtanks.Containers
{
    /// <summary>
    /// Generates the two meshes a rectangular tank is drawn with: the closed liquid volume and the glass shell around
    /// it, open at the tank's open faces (the top by default), both from the tank's <see cref="BoxTankVolume"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The liquid mesh is the inner volume exactly: a closed box (top cap included), because the liquid shaders
    /// draw its front faces for the water body and its back faces for the free surface. The glass shell wraps it
    /// with walls <see cref="WallThickness"/> thick on every closed face and none on the open faces, so the liquid
    /// sits inset from the outside of the glass by one wall thickness.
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

        /// <summary>Open faces of the tank this component belongs to (from its <see cref="BoxTankVolume"/>).</summary>
        public BoxFaces OpenFaces => GetComponent<BoxTankVolume>().OpenFaces;

        /// <summary>Outer size of the glass shell: inner size plus a wall on each closed face.</summary>
        public Vector3 OuterSize => OuterSizeFor(InnerSize, _wallThickness, OpenFaces);

        /// <summary>Centre of the glass shell's outer box in tank space (shifted towards the closed faces).</summary>
        public Vector3 OuterCenter => OuterCenterFor(_wallThickness, OpenFaces);

        /// <inheritdoc />
        public Mesh CreateLiquidMesh()
        {
            return CreateLiquidMesh(InnerSize);
        }

        /// <inheritdoc />
        public Mesh CreateGlassMesh()
        {
            return CreateGlassMesh(InnerSize, _wallThickness, OpenFaces);
        }

        /// <summary>Outer size of an open-top shell around <paramref name="innerSize"/> with walls <paramref name="wall"/> thick.</summary>
        public static Vector3 OuterSizeFor(Vector3 innerSize, float wall)
        {
            return OuterSizeFor(innerSize, wall, BoxFaces.Top);
        }

        /// <summary>Outer size of a shell with a wall <paramref name="wall"/> thick on every face that is not open.</summary>
        public static Vector3 OuterSizeFor(Vector3 innerSize, float wall, BoxFaces openFaces)
        {
            return innerSize + wall * new Vector3(
                ClosedCount(openFaces, BoxFaces.NegativeX, BoxFaces.PositiveX),
                ClosedCount(openFaces, BoxFaces.Bottom, BoxFaces.Top),
                ClosedCount(openFaces, BoxFaces.NegativeZ, BoxFaces.PositiveZ));
        }

        /// <summary>Centre of the shell's outer box: half a wall towards each closed face whose opposite face is open.</summary>
        public static Vector3 OuterCenterFor(float wall, BoxFaces openFaces)
        {
            return 0.5f * wall * new Vector3(
                Closed(openFaces, BoxFaces.PositiveX) - Closed(openFaces, BoxFaces.NegativeX),
                Closed(openFaces, BoxFaces.Top) - Closed(openFaces, BoxFaces.Bottom),
                Closed(openFaces, BoxFaces.PositiveZ) - Closed(openFaces, BoxFaces.NegativeZ));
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

        /// <summary>An open-top glass shell around the inner volume (see the overload with open faces).</summary>
        public static Mesh CreateGlassMesh(Vector3 innerSize, float wall)
        {
            return CreateGlassMesh(innerSize, wall, BoxFaces.Top);
        }

        /// <summary>
        /// A glass shell around the inner volume with a wall <paramref name="wall"/> thick on every face that is not
        /// in <paramref name="openFaces"/>: a closed solid (outer skin with normals out, inner skin facing the liquid,
        /// and rims framing each opening), so transparent back-face culling shows both glass surfaces correctly.
        /// </summary>
        /// <remarks>
        /// Built on a grid: along each axis the shell spans the inner interval [−h, h] plus a wall layer on each
        /// closed side, giving at most 3 × 3 × 3 cells. Every cell except the inner one is glass, and a quad is
        /// emitted wherever glass meets air (the inside, an opening, or the outside). Neighbouring quads share whole
        /// edges, so the shell has no T-junctions that could show hairline cracks. With only the top open this is the
        /// usual open tank (walls and floor, a rim across the top of the walls).
        /// </remarks>
        public static Mesh CreateGlassMesh(Vector3 innerSize, float wall, BoxFaces openFaces)
        {
            wall = Mathf.Max(wall, MinimumWallThickness);
            Vector3 h = 0.5f * innerSize;
            float[] xs = AxisPlanes(h.x, wall, openFaces, BoxFaces.NegativeX, BoxFaces.PositiveX, out int innerX);
            float[] ys = AxisPlanes(h.y, wall, openFaces, BoxFaces.Bottom, BoxFaces.Top, out int innerY);
            float[] zs = AxisPlanes(h.z, wall, openFaces, BoxFaces.NegativeZ, BoxFaces.PositiveZ, out int innerZ);
            int nx = xs.Length - 1;
            int ny = ys.Length - 1;
            int nz = zs.Length - 1;

            bool IsGlass(int i, int j, int k)
            {
                bool inGrid = i >= 0 && j >= 0 && k >= 0 && i < nx && j < ny && k < nz;
                return inGrid && !(i == innerX && j == innerY && k == innerZ);
            }

            var builder = new QuadBuilder(64);
            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < ny; j++)
                {
                    for (int k = 0; k < nz; k++)
                    {
                        if (!IsGlass(i, j, k))
                        {
                            continue;
                        }

                        float x0 = xs[i], x1 = xs[i + 1], y0 = ys[j], y1 = ys[j + 1], z0 = zs[k], z1 = zs[k + 1];
                        if (!IsGlass(i + 1, j, k))
                        {
                            builder.AddQuad(new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1),
                                new Vector3(x1, y0, z1), Vector3.right);
                        }

                        if (!IsGlass(i - 1, j, k))
                        {
                            builder.AddQuad(new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x0, y1, z1),
                                new Vector3(x0, y0, z1), Vector3.left);
                        }

                        if (!IsGlass(i, j + 1, k))
                        {
                            builder.AddQuad(new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1),
                                new Vector3(x0, y1, z1), Vector3.up);
                        }

                        if (!IsGlass(i, j - 1, k))
                        {
                            builder.AddQuad(new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y0, z1),
                                new Vector3(x0, y0, z1), Vector3.down);
                        }

                        if (!IsGlass(i, j, k + 1))
                        {
                            builder.AddQuad(new Vector3(x0, y0, z1), new Vector3(x1, y0, z1), new Vector3(x1, y1, z1),
                                new Vector3(x0, y1, z1), Vector3.forward);
                        }

                        if (!IsGlass(i, j, k - 1))
                        {
                            builder.AddQuad(new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y1, z0),
                                new Vector3(x0, y1, z0), Vector3.back);
                        }
                    }
                }
            }

            return builder.ToMesh("GlassShell");
        }

        /// <summary>
        /// Cell boundaries along one axis: −h − wall (if the negative face is closed), −h, h, h + wall (if the
        /// positive face is closed). <paramref name="innerIndex"/> is the index of the [−h, h] interval.
        /// </summary>
        private static float[] AxisPlanes(float half, float wall, BoxFaces openFaces, BoxFaces negative,
            BoxFaces positive, out int innerIndex)
        {
            bool negativeClosed = (openFaces & negative) == 0;
            bool positiveClosed = (openFaces & positive) == 0;
            var planes = new List<float>(4);
            if (negativeClosed)
            {
                planes.Add(-half - wall);
            }

            innerIndex = planes.Count;
            planes.Add(-half);
            planes.Add(half);
            if (positiveClosed)
            {
                planes.Add(half + wall);
            }

            return planes.ToArray();
        }

        private static float Closed(BoxFaces openFaces, BoxFaces face)
        {
            return (openFaces & face) == 0 ? 1f : 0f;
        }

        private static float ClosedCount(BoxFaces openFaces, BoxFaces negative, BoxFaces positive)
        {
            return Closed(openFaces, negative) + Closed(openFaces, positive);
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
