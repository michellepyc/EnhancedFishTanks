// Openings that liquid can pour out of: which box faces are open (BoxFaces), one opening (ContainerOpening,
// OpeningShape), the containers that have them (ITankOpenings) and the pour math (OpeningMath).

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
    /// A flat opening in a container's wall, in the container's local space: where liquid can pour out. Everything else
    /// of the container is closed glass.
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
    /// pours out through them. Openings are in the same local space as
    /// <see cref="ITankVolume.LocalBounds"/>.
    /// </summary>
    public interface ITankOpenings
    {
        /// <summary>Number of openings.</summary>
        int OpeningCount { get; }

        /// <summary>Opening <paramref name="index"/> (0 ≤ index &lt; <see cref="OpeningCount"/>), in local space.</summary>
        ContainerOpening GetOpening(int index);
    }

    /// <summary>
    /// Pure math for container openings: which faces of a box are open, where liquid first spills over an opening's
    /// edge, how fast it pours, and whether a falling stream passes in through an opening.
    /// </summary>
    /// <remarks>
    /// Weir flow over an edge, Q = C_d·⅔·w·√(2g)·h^1.5; orifice flow through a submerged opening, Q = C_d·A·√(2gd);
    /// slowed for viscous liquids. Sources and approximations: Physics.md §9.
    /// </remarks>
    public static class OpeningMath
    {
        /// <summary>Discharge coefficient of a sharp-edged opening.</summary>
        public const float DischargeCoefficient = 0.62f;

        /// <summary>Kinematic viscosity (m²/s) at which pouring is halved (APPROXIMATE).</summary>
        public const float PourHalfViscosity = 2e-4f;

        /// <summary>
        /// Height (m) of liquid that surface tension holds above a rim without pouring (APPROXIMATE: a glass can be
        /// filled 2–3 mm above its rim before it runs over, of the order of water's capillary length √(σ/ρg) ≈ 2.7 mm).
        /// Pouring stops once the head falls to it. Without it the weir's flow, which falls as h^1.5 while the spilling
        /// chord of a round lip narrows too, keeps it trickling out for tens of seconds.
        /// </summary>
        public const float HeldFilm = 0.002f;

        /// <summary>
        /// Air must enter through a submerged opening while liquid leaves it: about half the free orifice flow
        /// (APPROXIMATE; a glugging bottle empties at roughly half the rate of a vented one).
        /// </summary>
        public const float SubmergedAirFactor = 0.5f;

        /// <summary>Number of open faces in <paramref name="faces"/>.</summary>
        public static int FaceCount(BoxFaces faces)
        {
            int count = 0;
            for (int bits = (int)faces; bits != 0; bits &= bits - 1)
            {
                count++;
            }

            return count;
        }

        /// <summary>
        /// The <paramref name="index"/>-th open face of a box with half extents <paramref name="h"/> (centred on the
        /// origin) as a rectangular opening, faces counted in the order Top, Bottom, +X, −X, +Z, −Z.
        /// </summary>
        public static ContainerOpening BoxOpening(Vector3 h, BoxFaces faces, int index)
        {
            int seen = 0;
            for (int bit = 0; bit < 6; bit++)
            {
                var face = (BoxFaces)(1 << bit);
                if ((faces & face) == 0)
                {
                    continue;
                }

                if (seen == index)
                {
                    return BoxFaceOpening(h, face);
                }

                seen++;
            }

            return BoxFaceOpening(h, BoxFaces.Top);
        }

        /// <summary>One face of the box [−h, h] as a rectangular opening (normal pointing out).</summary>
        public static ContainerOpening BoxFaceOpening(Vector3 h, BoxFaces face)
        {
            switch (face)
            {
                case BoxFaces.Bottom:
                    return ContainerOpening.Rectangle(new Vector3(0f, -h.y, 0f), Vector3.down, Vector3.right,
                        Vector3.forward, new Vector2(h.x, h.z));
                case BoxFaces.PositiveX:
                    return ContainerOpening.Rectangle(new Vector3(h.x, 0f, 0f), Vector3.right, Vector3.up,
                        Vector3.forward, new Vector2(h.y, h.z));
                case BoxFaces.NegativeX:
                    return ContainerOpening.Rectangle(new Vector3(-h.x, 0f, 0f), Vector3.left, Vector3.up,
                        Vector3.forward, new Vector2(h.y, h.z));
                case BoxFaces.PositiveZ:
                    return ContainerOpening.Rectangle(new Vector3(0f, 0f, h.z), Vector3.forward, Vector3.right,
                        Vector3.up, new Vector2(h.x, h.y));
                case BoxFaces.NegativeZ:
                    return ContainerOpening.Rectangle(new Vector3(0f, 0f, -h.z), Vector3.back, Vector3.right,
                        Vector3.up, new Vector2(h.x, h.y));
                default:
                    return ContainerOpening.Rectangle(new Vector3(0f, h.y, 0f), Vector3.up, Vector3.right,
                        Vector3.forward, new Vector2(h.x, h.z));
            }
        }

        /// <summary>
        /// The point of the opening's edge lowest along <paramref name="upLocal"/> (world up in the container's
        /// space): where liquid first spills. For a level opening every edge point is equally low; the centre of the
        /// most downhill edge is returned then.
        /// </summary>
        public static Vector3 LowestEdgePoint(in ContainerOpening opening, Vector3 upLocal)
        {
            float upU = Vector3.Dot(upLocal, opening.AxisU);
            float upV = Vector3.Dot(upLocal, opening.AxisV);
            if (opening.Shape == OpeningShape.Circle)
            {
                // Downhill direction within the opening's plane.
                var downhill = new Vector2(-upU, -upV);
                downhill = downhill.sqrMagnitude > 1e-10f ? downhill.normalized : new Vector2(1f, 0f);
                return opening.Centre + opening.Radius * (opening.AxisU * downhill.x + opening.AxisV * downhill.y);
            }

            // Rectangle: the corner furthest downhill; along an axis level with the ground, the middle of the edge.
            float u = Mathf.Abs(upU) < 1e-4f ? 0f : -Mathf.Sign(upU) * opening.HalfSize.x;
            float v = Mathf.Abs(upV) < 1e-4f ? 0f : -Mathf.Sign(upV) * opening.HalfSize.y;
            return opening.Centre + opening.AxisU * u + opening.AxisV * v;
        }

        /// <summary>
        /// Width (m) of the opening under water when the surface is <paramref name="head"/> above its lowest edge
        /// point: a rectangle spills over the whole of its lowest edge (the side most across the slope); a circle
        /// over its widest chord below the surface (measured along the opening's downhill slope): the chord at the
        /// surface line until that passes the centre, then the diameter.
        /// </summary>
        public static float SpillWidth(in ContainerOpening opening, Vector3 upLocal, float head)
        {
            if (head <= 0f)
            {
                return 0f;
            }

            float upU = Mathf.Abs(Vector3.Dot(upLocal, opening.AxisU));
            float upV = Mathf.Abs(Vector3.Dot(upLocal, opening.AxisV));
            if (opening.Shape == OpeningShape.Rectangle)
            {
                // The lowest edge runs along the axis that is more level with the ground.
                return upU < upV ? 2f * opening.HalfSize.x : 2f * opening.HalfSize.y;
            }

            // How far into the circle (along its plane) the water reaches: head over the plane's slope.
            float slope = Mathf.Max(Mathf.Sqrt(upU * upU + upV * upV), 0.05f);
            float into = Mathf.Min(head / slope, 2f * opening.Radius);
            float fromCentre = Mathf.Max(opening.Radius - into, 0f);
            return 2f * Mathf.Sqrt(Mathf.Max(opening.Radius * opening.Radius - fromCentre * fromCentre, 0f));
        }

        /// <summary>Flow (m³/s) over an edge of width <paramref name="width"/> with <paramref name="head"/> of liquid above it.</summary>
        public static float WeirFlow(float head, float width)
        {
            if (head <= 0f || width <= 0f)
            {
                return 0f;
            }

            return DischargeCoefficient * (2f / 3f) * width * Mathf.Sqrt(2f * SloshMath.Gravity) * head * Mathf.Sqrt(head);
        }

        /// <summary>Flow (m³/s) through a submerged opening of <paramref name="area"/> whose centre is <paramref name="depth"/> deep.</summary>
        public static float OrificeFlow(float area, float depth)
        {
            return DischargeCoefficient * Mathf.Max(area, 0f) * Mathf.Sqrt(2f * SloshMath.Gravity * Mathf.Max(depth, 0f));
        }

        /// <summary>How much of the thin-liquid flow a viscous liquid achieves: 1 / (1 + ν/ν½).</summary>
        public static float ViscousPourFactor(float kinematicViscosity)
        {
            return 1f / (1f + Mathf.Max(kinematicViscosity, 0f) / PourHalfViscosity);
        }

        /// <summary>
        /// Flow (m³/s) out of an opening with the liquid <paramref name="head"/> above its lowest edge point. Over the
        /// edge it is the weir flow over the spilling width; once the whole opening is under the surface
        /// (<paramref name="submerged"/>) it is the orifice flow at the depth of its centre, halved for the air that
        /// must bubble back in. Never more than the whole opening passing liquid at √(2gh), and slower for viscous
        /// liquids. Zero without a positive head.
        /// </summary>
        public static float PourRate(in ContainerOpening opening, Vector3 upLocal, float head, bool submerged,
            float centreDepth, float kinematicViscosity)
        {
            if (!(head > 0f))
            {
                return 0f;
            }

            float area = opening.Area;
            float limit = OrificeFlow(area, head);
            float flow = submerged
                ? SubmergedAirFactor * Mathf.Min(OrificeFlow(area, centreDepth), limit)
                : Mathf.Min(WeirFlow(head, SpillWidth(opening, upLocal, head)), limit);
            return flow * ViscousPourFactor(kinematicViscosity);
        }

        /// <summary>
        /// True if the segment from <paramref name="from"/> to <paramref name="to"/> (local space) crosses the
        /// opening's plane inside its outline: a stream passing through the opening rather than through glass.
        /// </summary>
        public static bool CrossesOpening(in ContainerOpening opening, Vector3 from, Vector3 to)
        {
            float d0 = Vector3.Dot(from - opening.Centre, opening.Normal);
            float d1 = Vector3.Dot(to - opening.Centre, opening.Normal);
            if ((d0 > 0f) == (d1 > 0f) || Mathf.Abs(d0 - d1) < 1e-9f)
            {
                return false;
            }

            Vector3 hit = from + (to - from) * (d0 / (d0 - d1)) - opening.Centre;
            float u = Vector3.Dot(hit, opening.AxisU);
            float v = Vector3.Dot(hit, opening.AxisV);
            return opening.Shape == OpeningShape.Circle
                ? u * u + v * v <= opening.Radius * opening.Radius
                : Mathf.Abs(u) <= opening.HalfSize.x && Mathf.Abs(v) <= opening.HalfSize.y;
        }
    }
}
