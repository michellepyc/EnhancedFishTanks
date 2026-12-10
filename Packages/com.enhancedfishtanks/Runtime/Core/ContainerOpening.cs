using System;
using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>Faces of a box container, as flags (used to say which faces are open).</summary>
    [Flags]
    public enum BoxFaces
    {
        /// <summary>No face.</summary>
        None = 0,

        /// <summary>The +Y face.</summary>
        Top = 1,

        /// <summary>The −Y face.</summary>
        Bottom = 2,

        /// <summary>The +X face.</summary>
        PositiveX = 4,

        /// <summary>The −X face.</summary>
        NegativeX = 8,

        /// <summary>The +Z face.</summary>
        PositiveZ = 16,

        /// <summary>The −Z face.</summary>
        NegativeZ = 32
    }

    /// <summary>Outline of a container opening.</summary>
    public enum OpeningShape
    {
        /// <summary>A rectangle with half-sizes along the opening's U and V axes.</summary>
        Rectangle,

        /// <summary>A circle (a cup's mouth, a bottle's neck).</summary>
        Circle
    }

    /// <summary>
    /// A flat opening in a container's wall, in the container's local space: where liquid can pour out and spray can
    /// fly through. Everything else of the container is closed glass.
    /// </summary>
    public readonly struct ContainerOpening
    {
        /// <summary>Centre of the opening (local).</summary>
        public readonly Vector3 Centre;

        /// <summary>Unit normal pointing out of the container (local).</summary>
        public readonly Vector3 Normal;

        /// <summary>First unit axis spanning the opening (local).</summary>
        public readonly Vector3 AxisU;

        /// <summary>Second unit axis spanning the opening (local).</summary>
        public readonly Vector3 AxisV;

        /// <summary>Rectangle or circle.</summary>
        public readonly OpeningShape Shape;

        /// <summary>Half-sizes along U and V (rectangle), or the radius in both (circle), in metres.</summary>
        public readonly Vector2 HalfSize;

        private ContainerOpening(Vector3 centre, Vector3 normal, Vector3 axisU, Vector3 axisV, OpeningShape shape,
            Vector2 halfSize)
        {
            Centre = centre;
            Normal = normal;
            AxisU = axisU;
            AxisV = axisV;
            Shape = shape;
            HalfSize = halfSize;
        }

        /// <summary>A rectangular opening with the given half-sizes along U and V.</summary>
        public static ContainerOpening Rectangle(Vector3 centre, Vector3 normal, Vector3 axisU, Vector3 axisV,
            Vector2 halfSize)
        {
            return new ContainerOpening(centre, normal, axisU, axisV, OpeningShape.Rectangle, halfSize);
        }

        /// <summary>A circular opening of the given radius.</summary>
        public static ContainerOpening Circle(Vector3 centre, Vector3 normal, Vector3 axisU, Vector3 axisV,
            float radius)
        {
            return new ContainerOpening(centre, normal, axisU, axisV, OpeningShape.Circle, new Vector2(radius, radius));
        }

        /// <summary>Radius of a circular opening (m).</summary>
        public float Radius => HalfSize.x;

        /// <summary>Area of the opening (m²).</summary>
        public float Area => Shape == OpeningShape.Circle ? Mathf.PI * Radius * Radius : 4f * HalfSize.x * HalfSize.y;
    }

    /// <summary>
    /// Optional companion of <see cref="ITankVolume"/> for containers that know their openings (open faces). Liquid
    /// pours out through them, and spray can leave only through them. Openings are in the same local space as
    /// <see cref="ITankVolume.LocalBounds"/>.
    /// </summary>
    public interface ITankOpenings
    {
        /// <summary>Number of openings.</summary>
        int OpeningCount { get; }

        /// <summary>Opening <paramref name="index"/> (0 ≤ index &lt; <see cref="OpeningCount"/>), in local space.</summary>
        ContainerOpening GetOpening(int index);
    }
}
