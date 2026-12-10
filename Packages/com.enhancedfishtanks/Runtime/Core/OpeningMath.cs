using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Pure math for container openings: which faces of a box are open, where liquid first spills over an opening's
    /// edge, how fast it pours, and whether a moving droplet passes through an opening or hits the glass.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Pouring uses the classic hydraulics formulas. Over an edge (a weir) with the liquid h above the lowest point of
    /// the edge: Q = C_d·⅔·w·√(2g)·h^(3/2), w the width of the edge under water. Through an opening entirely below
    /// the surface (an orifice, e.g. an upturned bottle's neck): Q = C_d·A·√(2g·d), d the depth of its centre.
    /// C_d ≈ 0.62 is the usual discharge coefficient for a sharp edge (Henderson, Open Channel Flow, ch. 6).
    /// </para>
    /// <para>
    /// Both formulas assume a thin liquid. Viscous liquids pour more slowly; a factor 1/(1 + ν/ν½) with
    /// ν½ = 2e-4 m²/s (APPROXIMATE, tuned so honey trickles while oil still pours) scales the flow.
    /// </para>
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
        /// chord of a round lip narrows too, keeps a stream trickling on for tens of seconds.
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

        /// <summary>Length (m) of the opening's edge.</summary>
        public static float Perimeter(in ContainerOpening opening)
        {
            return opening.Shape == OpeningShape.Circle
                ? 2f * Mathf.PI * opening.Radius
                : 4f * (opening.HalfSize.x + opening.HalfSize.y);
        }

        /// <summary>
        /// The point a fraction <paramref name="t"/> (0–1) of the way around the opening's edge (local space): around
        /// the circle from +U towards +V, or around the rectangle from its (+U, −V) corner the same way.
        /// </summary>
        public static Vector3 RimPoint(in ContainerOpening opening, float t)
        {
            t -= Mathf.Floor(t);
            if (opening.Shape == OpeningShape.Circle)
            {
                float angle = 2f * Mathf.PI * t;
                return opening.Centre + opening.Radius * (opening.AxisU * Mathf.Cos(angle) + opening.AxisV * Mathf.Sin(angle));
            }

            float a = opening.HalfSize.x;
            float b = opening.HalfSize.y;
            float s = t * 4f * (a + b);
            float u;
            float v;
            if (s < 2f * b)
            {
                u = a;
                v = -b + s;
            }
            else if (s < 2f * b + 2f * a)
            {
                u = a - (s - 2f * b);
                v = b;
            }
            else if (s < 4f * b + 2f * a)
            {
                u = -a;
                v = b - (s - 2f * b - 2f * a);
            }
            else
            {
                u = -a + (s - 4f * b - 2f * a);
                v = -b;
            }

            return opening.Centre + opening.AxisU * u + opening.AxisV * v;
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
        /// opening's plane inside its outline: a droplet passing through the opening rather than through glass.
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
