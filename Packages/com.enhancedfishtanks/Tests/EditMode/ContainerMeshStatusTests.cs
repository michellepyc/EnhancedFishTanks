using System.Collections.Generic;
using EnhancedFishtanks.Containers;
using NUnit.Framework;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Checks the out-of-date test for baked container meshes on a stand-in container: matching meshes pass, and a
    /// missing glass mesh, a glass or liquid mesh of the wrong size, or a pick proxy of the wrong size are reported.
    /// </summary>
    public class ContainerMeshStatusTests
    {
        private static readonly Bounds Inner = new Bounds(Vector3.zero, new Vector3(1f, 0.6f, 0.5f));
        private static readonly Vector3 OuterCenter = new Vector3(0f, -0.003f, 0f);
        private static readonly Vector3 OuterSize = new Vector3(1.012f, 0.606f, 0.512f);

        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created)
            {
                Object.DestroyImmediate(o);
            }

            _created.Clear();
        }

        [Test]
        public void MatchingMeshes_AreCurrent()
        {
            Assert.IsNull(ContainerMeshStatus.FindProblem(CreateSource(), Inner));
        }

        [Test]
        public void MissingGlassMesh_IsReported()
        {
            FakeSource source = CreateSource();
            source.Glass.sharedMesh = null;
            Assert.IsNotNull(ContainerMeshStatus.FindProblem(source, Inner));
        }

        [Test]
        public void GlassBakedBeforeAFaceWasClosed_IsReported()
        {
            // Closing the top adds a wall: the expected outer box grows by one wall thickness.
            FakeSource source = CreateSource();
            source.OuterSize = OuterSize + new Vector3(0f, 0.006f, 0f);
            source.OuterCenter = Vector3.zero;
            Assert.IsNotNull(ContainerMeshStatus.FindProblem(source, Inner));
        }

        [Test]
        public void LiquidOfTheOldSize_IsReported()
        {
            var resized = new Bounds(Vector3.zero, new Vector3(1.2f, 0.6f, 0.5f));
            Assert.IsNotNull(ContainerMeshStatus.FindProblem(CreateSource(), resized));
        }

        [Test]
        public void PickProxyOfTheOldSize_IsReported()
        {
            FakeSource source = CreateSource();
            source.PickProxy.size = OuterSize * 0.9f;
            Assert.IsNotNull(ContainerMeshStatus.FindProblem(source, Inner));
        }

        [Test]
        public void DifferencesWithinTheTolerance_AreCurrent()
        {
            FakeSource source = CreateSource();
            source.OuterSize = OuterSize + Vector3.one * (0.5f * ContainerMeshStatus.Tolerance);
            Assert.IsNull(ContainerMeshStatus.FindProblem(source, Inner));
        }

        /// <summary>A container whose glass, liquid and pick proxy all match <see cref="OuterSize"/> and <see cref="Inner"/>.</summary>
        private FakeSource CreateSource()
        {
            var gameObject = new GameObject("Container");
            _created.Add(gameObject);
            var source = new FakeSource
            {
                Glass = CreateFilter("Glass", gameObject, new Bounds(OuterCenter, OuterSize)),
                Liquid = CreateFilter("Liquid", gameObject, Inner),
                PickProxy = gameObject.AddComponent<BoxCollider>(),
                OuterCenter = OuterCenter,
                OuterSize = OuterSize
            };
            source.PickProxy.center = OuterCenter;
            source.PickProxy.size = OuterSize;
            return source;
        }

        private MeshFilter CreateFilter(string name, GameObject parent, Bounds bounds)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent.transform, false);
            var mesh = new Mesh { vertices = new[] { bounds.min, bounds.max } };
            _created.Add(mesh);
            var filter = child.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            return filter;
        }

        private sealed class FakeSource : IContainerMeshSource
        {
            public MeshFilter Glass;
            public MeshFilter Liquid;

            public BoxCollider PickProxy { get; set; }

            public Vector3 OuterCenter { get; set; }

            public Vector3 OuterSize { get; set; }

            public MeshFilter GlassMeshFilter => Glass;

            public IReadOnlyList<MeshFilter> LiquidMeshFilters => new[] { Liquid };

            public Mesh CreateLiquidMesh()
            {
                return null;
            }

            public Mesh CreateGlassMesh()
            {
                return null;
            }
        }
    }
}
