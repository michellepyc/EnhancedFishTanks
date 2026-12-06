using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Pure geometry for container volumes, expressed in the container's own (local) space.
    /// </summary>
    /// <remarks>
    /// Tank components convert world positions into local space, call these functions, and convert the results
    /// back. Keeping the geometry here, free of <c>UnityEngine.Object</c> dependencies, lets EditMode tests check
    /// every case (centre, near a wall, outside a face, outside a corner) without creating GameObjects.
    /// </remarks>
    public static class VolumeMath
    {
        /// <summary>
        /// Signed distance from a local-space point to the walls of an axis-aligned box centred at the origin.
        /// </summary>
        /// <remarks>
        /// Inside, the distance to the nearest face is min over axes of (hᵢ − |pᵢ|), and the inward normal points
        /// along that axis towards the centre. Outside, the distance to the box is the length of the per-axis
        /// overshoot q = max(|p| − h, 0); it is returned negated, with the inward normal pointing from the point
        /// back towards the nearest point on the box (−sign(p)·q / |q|). This is the standard box signed distance
        /// function (Quílez, "distance functions").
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

        /// <summary>
        /// Half of the vertical (world up) extent of a box with the given orientation: the height from its centre
        /// to its highest corner.
        /// </summary>
        /// <remarks>
        /// Projecting the eight corners c = Σ ±hᵢ·aᵢ onto up gives heights Σ ±hᵢ·(aᵢ·up); the largest is
        /// Σ hᵢ·|aᵢ·up|, where aᵢ are the box's local axes in world space. No corner loop needed.
        /// </remarks>
        /// <param name="rotation">World rotation of the box.</param>
        /// <param name="halfExtents">Half size along each local axis (metres).</param>
        public static float BoxVerticalHalfExtent(Quaternion rotation, Vector3 halfExtents)
        {
            // (aᵢ · up) is the y component of each rotated local axis.
            float xUp = (rotation * Vector3.right).y;
            float yUp = (rotation * Vector3.up).y;
            float zUp = (rotation * Vector3.forward).y;
            return Mathf.Abs(xUp) * halfExtents.x + Mathf.Abs(yUp) * halfExtents.y + Mathf.Abs(zUp) * halfExtents.z;
        }

        /// <summary>
        /// World height of a fill level between a container's lowest and highest points:
        /// min + fill·(max − min), with min/max = centre height ∓ vertical half extent.
        /// </summary>
        /// <param name="centerHeight">World height (y) of the container centre.</param>
        /// <param name="verticalHalfExtent">Distance from the centre to the highest point (see
        /// <see cref="BoxVerticalHalfExtent"/>).</param>
        /// <param name="fillLevel01">Fill fraction, clamped to [0, 1].</param>
        public static float FillHeight(float centerHeight, float verticalHalfExtent, float fillLevel01)
        {
            float min = centerHeight - verticalHalfExtent;
            float max = centerHeight + verticalHalfExtent;
            return min + Mathf.Clamp01(fillLevel01) * (max - min);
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
}
