using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Shared checks for generated container meshes: watertightness and signed volume.
    /// </summary>
    public static class MeshAssert
    {
        /// <summary>
        /// Asserts the mesh is a closed (watertight) surface: after welding coincident vertices, every directed edge
        /// is used exactly once and its opposite exists, so every undirected edge is shared by two triangles that
        /// traverse it in opposite directions.
        /// </summary>
        public static void AssertClosed(Mesh mesh)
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

            foreach (KeyValuePair<(Vector3Int, Vector3Int), int> edge in directedEdges)
            {
                Assert.AreEqual(1, edge.Value, $"edge {edge.Key} used more than once in the same direction");
                Assert.IsTrue(directedEdges.ContainsKey((edge.Key.Item2, edge.Key.Item1)),
                    $"edge {edge.Key} has no opposite: the mesh has a hole");
            }
        }

        /// <summary>
        /// Signed volume enclosed by a closed mesh, Σ a·((b − a) × (c − a))/6 over its triangles (divergence
        /// theorem). Positive when every triangle's front face (Unity winding) points outward.
        /// </summary>
        public static float SignedVolume(Mesh mesh)
        {
            Vector3[] vertices = mesh.vertices;
            int[] triangles = mesh.triangles;
            double volume = 0.0;
            for (int t = 0; t < triangles.Length; t += 3)
            {
                Vector3 a = vertices[triangles[t]];
                Vector3 b = vertices[triangles[t + 1]];
                Vector3 c = vertices[triangles[t + 2]];
                volume += Vector3.Dot(a, Vector3.Cross(b - a, c - a)) / 6.0;
            }

            return (float)volume;
        }

        private static Vector3Int Weld(Vector3 position)
        {
            // Quantize to 0.01 mm so coincident vertices (ring seams, caps meeting walls) compare equal.
            return Vector3Int.RoundToInt(position * 100000f);
        }
    }
}
