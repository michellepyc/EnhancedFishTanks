// Generated container meshes: IContainerMeshSource is a component that builds them, and ContainerMeshStatus
// checks whether a baked mesh is out of date.

using System.Collections.Generic;
using UnityEngine;

namespace EnhancedFishtanks.Containers
{
    /// <summary>
    /// Tells whether a container's baked meshes still match its settings: after changing a box tank's size, wall
    /// thickness or open faces, or a lathe profile, the glass and liquid meshes stay as they were baked until the
    /// container is baked again. The editor shows the result as a warning with a bake button.
    /// </summary>
    /// <remarks>
    /// Compares bounding boxes: glass against the expected outer box, liquid against
    /// <see cref="ITankVolume.LocalBounds"/>, the pick proxy against the glass. A lathe reshaped within the same
    /// height and widest radius is not detected.
    /// </remarks>
    public static class ContainerMeshStatus
    {
        /// <summary>Largest difference (m) between a baked bounding box and the expected one still counted as current.</summary>
        public const float Tolerance = 0.0005f;

        /// <summary>
        /// Null if the baked meshes of <paramref name="source"/> match its settings and the inner bounds
        /// <paramref name="innerBounds"/> (local space); otherwise a short description of what is out of date.
        /// </summary>
        public static string FindProblem(IContainerMeshSource source, Bounds innerBounds)
        {
            MeshFilter glass = source.GlassMeshFilter;
            if (glass == null || glass.sharedMesh == null)
            {
                return "The glass has no baked mesh.";
            }

            if (!Matches(glass.sharedMesh.bounds, source.OuterCenter, source.OuterSize))
            {
                return "The glass mesh does not match the container's size or open faces.";
            }

            foreach (MeshFilter liquid in source.LiquidMeshFilters)
            {
                if (liquid != null && (liquid.sharedMesh == null ||
                                       !Matches(liquid.sharedMesh.bounds, innerBounds.center, innerBounds.size)))
                {
                    return "The liquid mesh does not match the container's inner size.";
                }
            }

            BoxCollider proxy = source.PickProxy;
            if (proxy != null && !Matches(new Bounds(proxy.center, proxy.size), source.OuterCenter, source.OuterSize))
            {
                return "The pick proxy does not match the glass.";
            }

            return null;
        }

        private static bool Matches(Bounds bounds, Vector3 center, Vector3 size)
        {
            return MaxAbs(bounds.center - center) <= Tolerance && MaxAbs(bounds.size - size) <= Tolerance;
        }

        private static float MaxAbs(Vector3 v)
        {
            return Mathf.Max(Mathf.Abs(v.x), Mathf.Max(Mathf.Abs(v.y), Mathf.Abs(v.z)));
        }
    }

    /// <summary>
    /// A component that can generate a container's liquid and glass meshes and knows where to put them.
    /// </summary>
    /// <remarks>
    /// The editor's baker works only through this interface, so any container shape bakes the same way.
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
