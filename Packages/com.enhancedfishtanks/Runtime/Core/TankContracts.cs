using System;
using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// How a tank is moving, measured from its Transform alone.
    /// </summary>
    /// <remarks>
    /// This is the shared motion input of the system: the liquid maps it to slosh, and agents living in the tank
    /// (fish) map it to stress. Exactly one component per tank computes these values each frame
    /// (<c>TankMotionState</c>), so every consumer sees the same numbers. All vectors are in world space and SI
    /// units. Consumers should read the values after <see cref="MotionUpdated"/> fires, or in any Update that runs
    /// after execution order -200.
    /// </remarks>
    public interface ITankMotionSource
    {
        /// <summary>Linear velocity of the measurement point (the liquid centre), in m/s, world space.</summary>
        Vector3 LinearVelocity { get; }

        /// <summary>
        /// Low-pass filtered linear acceleration of the measurement point, in m/s², world space.
        /// Gravity is NOT included: a tank at rest reads zero.
        /// </summary>
        Vector3 LinearAcceleration { get; }

        /// <summary>Angular velocity as world axis × rate, in rad/s.</summary>
        Vector3 AngularVelocity { get; }

        /// <summary>
        /// A non-negative scalar measure of how violently the tank is moving. It combines linear acceleration and
        /// angular speed, then follows an attack/release envelope (rises quickly, decays slowly) so it does not
        /// flicker from frame to frame. Intended as the input to agent stress.
        /// </summary>
        float Agitation { get; }

        /// <summary>Raised once per frame, after all values above have been updated.</summary>
        event Action<ITankMotionSource> MotionUpdated;
    }

    /// <summary>
    /// Where the inner walls of a container are. Shape-agnostic: implemented by box tanks and by lathed
    /// (revolved-profile) cups and bottles.
    /// </summary>
    /// <remarks>
    /// Containment in this system is pure math, not physics colliders. Agents keep themselves inside by querying
    /// the signed distance and its inward normal. All positions are in world space and metres.
    /// </remarks>
    public interface ITankVolume
    {
        /// <summary>The inner (liquid-holding) volume's bounds in the tank's local space.</summary>
        Bounds LocalBounds { get; }

        /// <summary>
        /// Signed distance from a point to the nearest inner wall: positive inside, negative outside, in metres.
        /// </summary>
        /// <param name="worldPosition">Query point in world space.</param>
        /// <param name="inwardNormal">
        /// Unit vector in world space pointing from the nearest wall into the volume. Moving a point along it
        /// increases the signed distance.
        /// </param>
        float SignedDistanceToWall(Vector3 worldPosition, out Vector3 inwardNormal);

        /// <summary>
        /// The point inside the volume nearest to <paramref name="worldPosition"/> that keeps at least
        /// <paramref name="margin"/> metres from every wall. Points already inside that margin are returned
        /// unchanged.
        /// </summary>
        Vector3 ClosestPointInside(Vector3 worldPosition, float margin);

        /// <summary>
        /// A uniformly distributed random point inside the volume, at least <paramref name="margin"/> metres from
        /// every wall, in world space. Deterministic for a given seeded <paramref name="random"/>.
        /// </summary>
        Vector3 RandomPointInside(float margin, System.Random random);
    }

    /// <summary>
    /// Where the liquid's free surface is. Agents stay below it; floating props read it.
    /// </summary>
    /// <remarks>
    /// The plane is the physical MEAN surface produced by the slosh model. Cosmetic ripples drawn by the shader are
    /// deliberately excluded, so gameplay queries stay smooth and stable.
    /// </remarks>
    public interface IWaterSurface
    {
        /// <summary>
        /// The mean free-surface plane in world space. Its normal points OUT of the liquid (straight up when the
        /// liquid is at rest). Cosmetic ripples are not included.
        /// </summary>
        Plane SurfacePlane { get; }

        /// <summary>How full the container is, from 0 (empty) to 1 (full).</summary>
        float FillLevel01 { get; }

        /// <summary>
        /// Signed depth of a world-space point below the mean surface, in metres: positive below the surface
        /// (in the liquid), negative above it.
        /// </summary>
        float SignedDepth(Vector3 worldPosition);

        /// <summary>Raised once per frame, after the surface plane has been updated.</summary>
        event Action<IWaterSurface> SurfaceUpdated;
    }
}
