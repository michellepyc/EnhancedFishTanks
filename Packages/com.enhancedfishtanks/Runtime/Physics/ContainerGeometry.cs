// Container shapes: ContainerShape (a box or a lathe, as the fill solver sees it), VolumeMath for a box's walls
// and LatheMath for a revolved profile such as a cup or bottle.

using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// The inner shape of a container as the volume solvers see it: either a box centred on its origin, or a lathed
    /// shape (radius samples up an axis from 0 to its height). Pure data plus thin wrappers over <see cref="FillMath"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="Key"/> changes whenever the shape does (a lathe's uses its height and widest radius), so callers
    /// can cache solves.
    /// </remarks>
    public readonly struct ContainerShape
    {
        /// <summary>True for a lathed container, false for a box.</summary>
        public readonly bool IsLathe;

        /// <summary>Box half extents (m); unused for a lathe.</summary>
        public readonly Vector3 HalfExtents;

        /// <summary>Lathe radius samples (m), shared with the caller (not copied); null for a box.</summary>
        public readonly float[] Radii;

        /// <summary>Lathe height (m); unused for a box.</summary>
        public readonly float Height;

        /// <summary>Changes whenever the shape does: box size, or lathe (height, widest radius).</summary>
        public readonly Vector3 Key;

        private ContainerShape(bool isLathe, Vector3 halfExtents, float[] radii, float height, Vector3 key)
        {
            IsLathe = isLathe;
            HalfExtents = halfExtents;
            Radii = radii;
            Height = height;
            Key = key;
        }

        /// <summary>A box of the given half extents, centred on the origin.</summary>
        public static ContainerShape Box(Vector3 halfExtents)
        {
            return new ContainerShape(false, halfExtents, null, 0f, halfExtents);
        }

        /// <summary>A lathed shape of the given radius samples and height, standing on the origin.</summary>
        public static ContainerShape Lathe(float[] radii, float height)
        {
            return new ContainerShape(true, Vector3.zero, radii, height,
                new Vector3(height, LatheMath.MaxRadius(radii), -1f));
        }

        /// <summary>Volume (m³) of the shape on the side u·p ≤ <paramref name="level"/>.</summary>
        public double VolumeBelow(Vector3 upLocal, double level)
        {
            return IsLathe
                ? FillMath.LatheVolumeBelow(Radii, Height, upLocal, level)
                : FillMath.BoxVolumeBelow(HalfExtents, upLocal, level);
        }

        /// <summary>The level with <paramref name="volume"/> (m³) of the shape below it.</summary>
        public double SolveLevel(Vector3 upLocal, double volume)
        {
            return IsLathe
                ? FillMath.SolveLatheLevel(Radii, Height, upLocal, volume)
                : FillMath.SolveBoxLevel(HalfExtents, upLocal, volume);
        }

        /// <summary>Lowest and highest level of the shape along <paramref name="upLocal"/>.</summary>
        public void LevelRange(Vector3 upLocal, out double min, out double max)
        {
            if (IsLathe)
            {
                FillMath.LatheLevelRange(Radii, Height, upLocal, out min, out max);
            }
            else
            {
                FillMath.BoxLevelRange(HalfExtents, upLocal, out min, out max);
            }
        }

        /// <summary>Everything the shape holds (m³).</summary>
        public double MaximumVolume => IsLathe
            ? FillMath.LatheVolumeBelow(Radii, Height, Vector3.up, Height)
            : 8.0 * HalfExtents.x * HalfExtents.y * HalfExtents.z;

        /// <summary>Volume (m³) of the upright shape filled to <paramref name="fill01"/> of its height.</summary>
        public double UprightVolume(float fill01)
        {
            fill01 = Mathf.Clamp01(fill01);
            return IsLathe
                ? FillMath.LatheVolumeBelow(Radii, Height, Vector3.up, fill01 * Height)
                : MaximumVolume * fill01;
        }

        /// <summary>The fraction of its height an upright shape holding <paramref name="volume"/> (m³) is filled to.</summary>
        public float FillForVolume(double volume)
        {
            double maximum = MaximumVolume;
            if (maximum <= 0.0)
            {
                return 0f;
            }

            volume = System.Math.Min(System.Math.Max(volume, 0.0), maximum);
            return IsLathe
                ? Mathf.Clamp01((float)(FillMath.SolveLatheLevel(Radii, Height, Vector3.up, volume) / Height))
                : Mathf.Clamp01((float)(volume / maximum));
        }
    }

    /// <summary>
    /// Geometry of a box tank's inner volume, in the container's local space.
    /// </summary>
    public static class VolumeMath
    {
        /// <summary>
        /// Signed distance from a local-space point to the walls of an axis-aligned box centred at the origin.
        /// </summary>
        /// <remarks>
        /// The standard box signed distance (Quílez): inside min(hᵢ − |pᵢ|); outside −|max(|p| − h, 0)|.
        /// </remarks>
        /// <param name="localPoint">Query point in the box's local space (metres).</param>
        /// <param name="halfExtents">Half the inner size along each axis (metres, all positive).</param>
        /// <param name="inwardNormal">Unit inward normal in local space.</param>
        /// <returns>Positive inside, negative outside, zero on a wall (metres).</returns>
        public static float BoxSignedDistance(Vector3 localPoint, Vector3 halfExtents, out Vector3 inwardNormal)
        {
            Vector3 absolute = new Vector3(Mathf.Abs(localPoint.x), Mathf.Abs(localPoint.y), Mathf.Abs(localPoint.z));
            Vector3 overshoot = new Vector3(
                Mathf.Max(absolute.x - halfExtents.x, 0f),
                Mathf.Max(absolute.y - halfExtents.y, 0f),
                Mathf.Max(absolute.z - halfExtents.z, 0f));

            float outsideDistance = overshoot.magnitude;
            if (outsideDistance > 0f)
            {
                // Outside: point back towards the box along the overshoot vector, mirrored into p's octant.
                inwardNormal = new Vector3(
                    -SignOrPositive(localPoint.x) * overshoot.x,
                    -SignOrPositive(localPoint.y) * overshoot.y,
                    -SignOrPositive(localPoint.z) * overshoot.z) / outsideDistance;
                return -outsideDistance;
            }

            // Inside (or exactly on a wall): distance to each pair of faces along each axis.
            float distanceX = halfExtents.x - absolute.x;
            float distanceY = halfExtents.y - absolute.y;
            float distanceZ = halfExtents.z - absolute.z;

            if (distanceX <= distanceY && distanceX <= distanceZ)
            {
                inwardNormal = new Vector3(-SignOrPositive(localPoint.x), 0f, 0f);
                return distanceX;
            }

            if (distanceY <= distanceZ)
            {
                inwardNormal = new Vector3(0f, -SignOrPositive(localPoint.y), 0f);
                return distanceY;
            }

            inwardNormal = new Vector3(0f, 0f, -SignOrPositive(localPoint.z));
            return distanceZ;
        }

        /// <summary>
        /// The point inside the box, at least <paramref name="margin"/> from every face, nearest to
        /// <paramref name="localPoint"/> (local space). If the margin exceeds a half extent, that axis collapses
        /// to the centre plane.
        /// </summary>
        public static Vector3 BoxClosestPointInside(Vector3 localPoint, Vector3 halfExtents, float margin)
        {
            Vector3 allowed = ShrunkHalfExtents(halfExtents, margin);
            return new Vector3(
                Mathf.Clamp(localPoint.x, -allowed.x, allowed.x),
                Mathf.Clamp(localPoint.y, -allowed.y, allowed.y),
                Mathf.Clamp(localPoint.z, -allowed.z, allowed.z));
        }

        /// <summary>
        /// A uniformly distributed local-space point inside the box, at least <paramref name="margin"/> from every
        /// face. Three draws from <paramref name="random"/> per call, so a seeded generator gives a reproducible
        /// sequence.
        /// </summary>
        public static Vector3 BoxRandomPointInside(Vector3 halfExtents, float margin, System.Random random)
        {
            Vector3 allowed = ShrunkHalfExtents(halfExtents, margin);
            // Uniform in a box = independent uniform per axis on [−h', h'].
            return new Vector3(
                (float)(random.NextDouble() * 2.0 - 1.0) * allowed.x,
                (float)(random.NextDouble() * 2.0 - 1.0) * allowed.y,
                (float)(random.NextDouble() * 2.0 - 1.0) * allowed.z);
        }

        /// <summary>Half extents reduced by a (non-negative) margin, never below zero.</summary>
        public static Vector3 ShrunkHalfExtents(Vector3 halfExtents, float margin)
        {
            float clampedMargin = Mathf.Max(margin, 0f);
            return new Vector3(
                Mathf.Max(halfExtents.x - clampedMargin, 0f),
                Mathf.Max(halfExtents.y - clampedMargin, 0f),
                Mathf.Max(halfExtents.z - clampedMargin, 0f));
        }

        /// <summary>
        /// +1 for zero and positive values, −1 for negative ones. Zero must map to a definite side so that a point
        /// exactly on a symmetry plane still gets a unit normal; this is spelled out rather than relying on
        /// <see cref="Mathf.Sign"/>, whose zero case differs from <c>System.Math.Sign</c>.
        /// </summary>
        private static float SignOrPositive(float value)
        {
            return value < 0f ? -1f : 1f;
        }
    }

    /// <summary>
    /// Pure geometry for lathed (revolved-profile) containers such as cups and bottles, in the container's local
    /// space: origin at the centre of the inner floor, axis along +Y, liquid height y ∈ [0, H].
    /// </summary>
    /// <remarks>
    /// The inner shape is equally spaced radius samples from the floor to the top, linearly interpolated and revolved
    /// about Y.
    /// </remarks>
    public static class LatheMath
    {
        /// <summary>Smallest radius used anywhere (m); keeps the profile and its normals well defined.</summary>
        public const float MinimumRadius = 0.001f;

        /// <summary>Most attempts <see cref="RandomPointInside"/> makes before falling back to the axis.</summary>
        public const int MaximumRandomAttempts = 64;

        /// <summary>
        /// Inner radius at height y, linearly interpolated between the equally spaced samples (bottom to top).
        /// Heights outside [0, H] use the nearest end sample.
        /// </summary>
        /// <param name="radii">Radius samples (m), at least two, bottom to top.</param>
        /// <param name="height">Profile height H (m).</param>
        /// <param name="y">Height above the floor (m).</param>
        public static float RadiusAt(float[] radii, float height, float y)
        {
            int last = radii.Length - 1;
            float t = Mathf.Clamp01(y / Mathf.Max(height, 1e-4f)) * last;
            int index = Mathf.Min(Mathf.FloorToInt(t), last - 1);
            return Mathf.Max(Mathf.Lerp(radii[index], radii[index + 1], t - index), MinimumRadius);
        }

        /// <summary>Largest radius of the profile (m).</summary>
        public static float MaxRadius(float[] radii)
        {
            float max = MinimumRadius;
            for (int i = 0; i < radii.Length; i++)
            {
                max = Mathf.Max(max, radii[i]);
            }

            return max;
        }

        /// <summary>
        /// Inner volume (m³) of the revolved profile: the sum of the conical frusta between neighbouring samples,
        /// V = Σ π·Δy/3·(r₀² + r₀r₁ + r₁²), exact for a linearly interpolated profile.
        /// </summary>
        public static float Volume(float[] radii, float height)
        {
            float segment = height / (radii.Length - 1);
            float volume = 0f;
            for (int i = 0; i < radii.Length - 1; i++)
            {
                float r0 = radii[i];
                float r1 = radii[i + 1];
                volume += Mathf.PI * segment / 3f * (r0 * r0 + r0 * r1 + r1 * r1);
            }

            return volume;
        }

        /// <summary>
        /// Signed distance from a local point to the inner walls: positive inside, negative outside (m).
        /// </summary>
        /// <remarks>
        /// Inside: the smallest of R(y) − r, y and H − y, with the matching inward normal. Outside: the overshoots
        /// combined like a box signed distance. APPROXIMATE on sloping walls (a bottle's shoulder), where R(y) − r is
        /// horizontal and a little too large; exact for straight sides.
        /// </remarks>
        public static float SignedDistance(Vector3 localPoint, float[] radii, float height, out Vector3 inwardNormal)
        {
            float radial = Mathf.Sqrt(localPoint.x * localPoint.x + localPoint.z * localPoint.z);
            // Towards the axis; at the axis itself any horizontal direction is valid.
            Vector3 radialInward = radial > 1e-6f
                ? new Vector3(-localPoint.x / radial, 0f, -localPoint.z / radial)
                : Vector3.left;

            float wallGap = RadiusAt(radii, height, localPoint.y) - radial;
            float floorGap = localPoint.y;
            float topGap = height - localPoint.y;

            if (wallGap >= 0f && floorGap >= 0f && topGap >= 0f)
            {
                if (wallGap <= floorGap && wallGap <= topGap)
                {
                    inwardNormal = radialInward;
                    return wallGap;
                }

                if (floorGap <= topGap)
                {
                    inwardNormal = Vector3.up;
                    return floorGap;
                }

                inwardNormal = Vector3.down;
                return topGap;
            }

            // Outside: combine the overshoots (floor and top cannot both be exceeded).
            float wallOver = Mathf.Max(-wallGap, 0f);
            float verticalOver = Mathf.Max(-floorGap, 0f) + Mathf.Max(-topGap, 0f);
            float distance = Mathf.Sqrt(wallOver * wallOver + verticalOver * verticalOver);
            Vector3 verticalInward = floorGap < 0f ? Vector3.up : Vector3.down;
            inwardNormal = (radialInward * wallOver + verticalInward * verticalOver) / distance;
            return -distance;
        }

        /// <summary>
        /// The point inside the container, at least <paramref name="margin"/> from the floor, top and side wall,
        /// nearest to <paramref name="localPoint"/>: height clamped first, then the radius at that height. If the
        /// margin does not fit, that dimension collapses to the axis or mid-height.
        /// </summary>
        public static Vector3 ClosestPointInside(Vector3 localPoint, float[] radii, float height, float margin)
        {
            float m = Mathf.Max(margin, 0f);
            float y = m <= 0.5f * height ? Mathf.Clamp(localPoint.y, m, height - m) : 0.5f * height;
            float allowed = Mathf.Max(RadiusAt(radii, height, y) - m, 0f);
            Vector2 horizontal = new Vector2(localPoint.x, localPoint.z);
            float radial = horizontal.magnitude;
            if (radial > allowed)
            {
                horizontal = radial > 1e-6f ? horizontal * (allowed / radial) : Vector2.zero;
            }

            return new Vector3(horizontal.x, y, horizontal.y);
        }

        /// <summary>
        /// A random local point inside the container, at least <paramref name="margin"/> from every wall.
        /// Rejection sampling: uniform in the bounding cylinder, kept if it fits under the profile. Deterministic
        /// for a seeded <paramref name="random"/>; after <see cref="MaximumRandomAttempts"/> misses (a margin too big
        /// for the profile) it returns the axis point at the drawn height.
        /// </summary>
        public static Vector3 RandomPointInside(float[] radii, float height, float margin, System.Random random)
        {
            float m = Mathf.Max(margin, 0f);
            float maxRadius = Mathf.Max(MaxRadius(radii) - m, 0f);
            float yMin = Mathf.Min(m, 0.5f * height);
            float yMax = Mathf.Max(height - m, 0.5f * height);
            float y = yMin;
            for (int attempt = 0; attempt < MaximumRandomAttempts; attempt++)
            {
                y = Mathf.Lerp(yMin, yMax, (float)random.NextDouble());
                // r = R√u gives points uniformly distributed over the disc's area.
                float r = maxRadius * Mathf.Sqrt((float)random.NextDouble());
                float angle = 2f * Mathf.PI * (float)random.NextDouble();
                if (r <= RadiusAt(radii, height, y) - m)
                {
                    return new Vector3(r * Mathf.Cos(angle), y, r * Mathf.Sin(angle));
                }
            }

            return new Vector3(0f, y, 0f);
        }
    }
}
