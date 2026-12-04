using System.Collections.Generic;
using EnhancedFishtanks.Containers;
using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks the generated box container meshes: sizes, closedness (the liquid shaders rely on a closed volume),
    /// outward-facing winding and normals, and an open top on the glass.
    /// </summary>
    public class BoxContainerMeshTests
    {
        private static readonly Vector3 InnerSize = new Vector3(1.0f, 0.6f, 0.5f);
        private const float Wall = 0.006f;
        private const float Tolerance = 1e-5f;

        [Test]
        public void LiquidMesh_SpansInnerVolume_AndIsClosed()
        {
            Mesh mesh = BoxContainerMesh.CreateLiquidMesh(InnerSize);
            try
            {
                AssertVector(Vector3.zero, mesh.bounds.center);
                AssertVector(InnerSize, mesh.bounds.size);
                Assert.AreEqual(12, mesh.triangles.Length / 3);
                AssertClosed(mesh);
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void LiquidMesh_WindingAndNormalsPointOutward()
        {
            Mesh mesh = BoxContainerMesh.CreateLiquidMesh(InnerSize);
            try
            {
                Vector3[] vertices = mesh.vertices;
                Vector3[] normals = mesh.normals;
                int[] triangles = mesh.triangles;
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    Vector3 a = vertices[triangles[t]];
                    Vector3 b = vertices[triangles[t + 1]];
                    Vector3 c = vertices[triangles[t + 2]];
                    Vector3 centroid = (a + b + c) / 3f;
                    Vector3 winding = Vector3.Cross(b - a, c - a);

                    // A convex volume centred on the origin: outward means pointing away from the origin.
                    Assert.That(Vector3.Dot(winding, centroid), Is.GreaterThan(0f), "winding faces inward");
                    Assert.That(Vector3.Dot(normals[triangles[t]], centroid), Is.GreaterThan(0f), "normal inward");
                }
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void GlassMesh_OuterSizeIncludesWallsAndFloor_AndIsClosed()
        {
            Mesh mesh = BoxContainerMesh.CreateGlassMesh(InnerSize, Wall);
            try
            {
                AssertVector(BoxContainerMesh.OuterSizeFor(InnerSize, Wall), mesh.bounds.size);
                Assert.AreEqual(-0.5f * Wall, mesh.bounds.center.y, Tolerance);
                // 5 outer + 5 inner + 4 rim quads.
                Assert.AreEqual(28, mesh.triangles.Length / 3);
                AssertClosed(mesh);
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void GlassMesh_TopIsOpen_AndInnerWallsFaceTheLiquid()
        {
            Mesh mesh = BoxContainerMesh.CreateGlassMesh(InnerSize, Wall);
            try
            {
                Vector3 half = 0.5f * InnerSize;
                Vector3[] vertices = mesh.vertices;
                int[] triangles = mesh.triangles;
                int innerSideFaces = 0;

                for (int t = 0; t < triangles.Length; t += 3)
                {
                    Vector3 a = vertices[triangles[t]];
                    Vector3 b = vertices[triangles[t + 1]];
                    Vector3 c = vertices[triangles[t + 2]];
                    Vector3 centroid = (a + b + c) / 3f;
                    Vector3 winding = Vector3.Cross(b - a, c - a).normalized;

                    // No geometry may cover the opening: a triangle at rim height must lie on the rim strips.
                    bool atTop = Mathf.Abs(centroid.y - half.y) < Tolerance && Mathf.Abs(winding.y) > 0.99f;
                    if (atTop)
                    {
                        bool onRim = Mathf.Abs(centroid.x) > half.x - Tolerance ||
                                     Mathf.Abs(centroid.z) > half.z - Tolerance;
                        Assert.IsTrue(onRim, $"triangle covers the opening at {centroid}");
                        Assert.That(winding.y, Is.GreaterThan(0.99f), "rim must face up");
                    }

                    // Inner side walls (at |x| = half.x or |z| = half.z, inside the outer skin) face the centre.
                    bool innerX = Mathf.Abs(Mathf.Abs(centroid.x) - half.x) < Tolerance && Mathf.Abs(winding.x) > 0.99f;
                    bool innerZ = Mathf.Abs(Mathf.Abs(centroid.z) - half.z) < Tolerance && Mathf.Abs(winding.z) > 0.99f;
                    if (innerX || innerZ)
                    {
                        Vector3 horizontal = new Vector3(centroid.x, 0f, centroid.z);
                        Assert.That(Vector3.Dot(winding, horizontal), Is.LessThan(0f), "inner wall faces outward");
                        innerSideFaces++;
                    }
                }

                Assert.AreEqual(8, innerSideFaces);
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        /// <summary>
        /// Asserts the mesh is a closed (watertight) surface: after welding coincident vertices, every undirected
        /// edge is shared by exactly two triangles, and they traverse it in opposite directions.
        /// </summary>
        private static void AssertClosed(Mesh mesh)
        {
            Vector3[] vertices = mesh.vertices;
            int[] triangles = mesh.triangles;
            var directedEdges = new Dictionary<(Vector3Int, Vector3Int), int>();

            for (int t = 0; t < triangles.Length; t += 3)
            {
                for (int e = 0; e < 3; e++)
                {
                    Vector3Int from = Weld(vertices[triangles[t + e]]);
                    Vector3Int to = Weld(vertices[triangles[t + (e + 1) % 3]]);
                    directedEdges.TryGetValue((from, to), out int count);
                    directedEdges[(from, to)] = count + 1;
                }
            }

            // Triangulated quads add a diagonal per face; it is shared by the quad's two triangles in opposite
            // directions, so the same rule covers it.
            foreach (KeyValuePair<(Vector3Int, Vector3Int), int> edge in directedEdges)
            {
                Assert.AreEqual(1, edge.Value, $"edge {edge.Key} used more than once in the same direction");
                Assert.IsTrue(directedEdges.ContainsKey((edge.Key.Item2, edge.Key.Item1)),
                    $"edge {edge.Key} has no opposite: the mesh has a hole");
            }
        }

        private static Vector3Int Weld(Vector3 position)
        {
            // Quantize to 0.1 mm so coincident vertices of neighbouring faces compare equal.
            return Vector3Int.RoundToInt(position * 10000f);
        }

        private static void AssertVector(Vector3 expected, Vector3 actual)
        {
            Assert.AreEqual(expected.x, actual.x, Tolerance, "x");
            Assert.AreEqual(expected.y, actual.y, Tolerance, "y");
            Assert.AreEqual(expected.z, actual.z, Tolerance, "z");
        }
    }
}
