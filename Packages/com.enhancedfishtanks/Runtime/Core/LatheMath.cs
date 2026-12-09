using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Pure geometry for lathed (revolved-profile) containers such as cups and bottles, in the container's local
    /// space: origin at the centre of the inner floor, axis along +Y, liquid height y ∈ [0, H].
    /// </summary>
    /// <remarks>
    /// The inner shape is a profile of equally spaced radius samples from the floor (y = 0) to the top (y = H),
    /// linearly interpolated, revolved about Y. Tank components convert world positions into this frame, call
    /// these functions and convert back; keeping the geometry here, free of <c>UnityEngine.Object</c> dependencies,
    /// lets EditMode tests check it directly.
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
        /// <para>
        /// Inside, the distance is the smallest of the radial gap R(y) − r (to the side wall), y (to the floor) and
        /// H − y (to the top), with the matching inward normal: radially towards the axis, up, or down. Outside, the
        /// per-term overshoots are combined like a box signed distance, −|max(−d, 0)|, with the normal pointing back
        /// in.
        /// </para>
        /// <para>
        /// APPROXIMATE on slanted parts of the profile (a bottle's shoulder): R(y) − r is a horizontal distance, a
        /// little larger than the true distance to a sloping wall, and the wall normal is taken as horizontal.
        /// Exact for straight-sided containers.
        /// </para>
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

        /// <summary>
        /// Half of the vertical (world up) extent of the container's bounding cylinder (radius R, height H) with the
        /// given orientation, measured from its centre: |a·up|·H/2 + R·√(1 − (a·up)²), where a is the cylinder axis.
        /// </summary>
        public static float VerticalHalfExtent(Quaternion rotation, float height, float maxRadius)
        {
            float axisUp = (rotation * Vector3.up).y;
            return Mathf.Abs(axisUp) * 0.5f * height + maxRadius * Mathf.Sqrt(Mathf.Max(0f, 1f - axisUp * axisUp));
        }
    }
}
