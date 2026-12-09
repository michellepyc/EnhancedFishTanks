using System.Collections.Generic;
using UnityEngine;

namespace EnhancedFishtanks.Containers
{
    /// <summary>
    /// A component that can generate a container's liquid and glass meshes and knows where to put them.
    /// </summary>
    /// <remarks>
    /// Implemented by <see cref="BoxContainerMesh"/> and <see cref="LatheContainerMesh"/>. The editor's mesh baker
    /// works only through this interface: it asks for the meshes, saves them as assets, assigns them to the filters
    /// and resizes the pick proxy, so any container shape can be baked the same way. Generation runs only while
    /// baking, never at runtime.
    /// </remarks>
    public interface IContainerMeshSource
    {
        /// <summary>Generates the closed liquid-volume mesh (caller owns the result).</summary>
        Mesh CreateLiquidMesh();

        /// <summary>Generates the glass shell mesh (caller owns the result).</summary>
        Mesh CreateGlassMesh();

        /// <summary>Filters that receive the liquid mesh.</summary>
        IReadOnlyList<MeshFilter> LiquidMeshFilters { get; }

        /// <summary>Filter that receives the glass mesh.</summary>
        MeshFilter GlassMeshFilter { get; }

        /// <summary>Optional trigger collider for mouse picking, resized to the glass's outer bounds; may be null.</summary>
        BoxCollider PickProxy { get; }

        /// <summary>Centre of the glass's outer bounding box, in the container's local space (m).</summary>
        Vector3 OuterCenter { get; }

        /// <summary>Size of the glass's outer bounding box (m).</summary>
        Vector3 OuterSize { get; }
    }
}
