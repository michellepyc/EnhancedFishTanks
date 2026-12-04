using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Pure, stateless math for turning a sequence of Transform poses into smooth motion signals.
    /// </summary>
    /// <remarks>
    /// <c>TankMotionState</c> calls these every frame. Keeping them static and free of <c>UnityEngine.Object</c>
    /// dependencies means EditMode tests can check them directly and every tank shares the same, verified math
    /// without sharing any state.
    /// </remarks>
    public static class MotionMath
    {
        /// <summary>
        /// Below this rotation angle (degrees) a frame-to-frame rotation is treated as no rotation at all, because
        /// the rotation axis returned by <see cref="Quaternion.ToAngleAxis"/> is numerically meaningless there.
        /// 1e-4° per frame is about 0.006 °/s at 60 Hz, far below anything visible.
        /// </summary>
        public const float MinimumRotationDegrees = 1e-4f;

        /// <summary>
        /// Angular velocity (world axis × rate, rad/s) that rotates <paramref name="previous"/> into
        /// <paramref name="current"/> over <paramref name="deltaTime"/> seconds, taking the shortest way round.
        /// </summary>
        /// <param name="previous">World rotation at the previous sample.</param>
        /// <param name="current">World rotation at the current sample.</param>
        /// <param name="deltaTime">Time between the samples, in seconds. Non-positive values return zero.</param>
        /// <returns>Angular velocity in rad/s; zero for no rotation or an invalid time step.</returns>
        public static Vector3 AngularVelocityFromRotations(Quaternion previous, Quaternion current, float deltaTime)
        {
            if (!(deltaTime > 0f))
            {
                // Paused or first frame: no meaningful rate exists. The negated test also rejects NaN.
                return Vector3.zero;
            }

            // World-space delta rotation: current = delta · previous  =>  delta = current · previous⁻¹.
            // Normalize both inputs first: accumulated float drift can push |q| slightly above 1, which makes
            // ToAngleAxis evaluate acos(w > 1) = NaN.
            Quaternion delta = Normalize(current) * Quaternion.Inverse(Normalize(previous));
            delta.ToAngleAxis(out float angleDegrees, out Vector3 axis);

            // ToAngleAxis returns an angle in [0°, 360°]. q and -q describe the same rotation, so 340° about +axis
            // is really -20° about +axis. Wrapping to (-180°, 180°] picks the short way round, which is what a
            // physical object did between two frames.
            if (angleDegrees > 180f)
            {
                angleDegrees -= 360f;
            }

            // Identity rotation: the axis is undefined (Unity returns an arbitrary or non-finite axis). Report no
            // rotation rather than a random direction.
            if (Mathf.Abs(angleDegrees) < MinimumRotationDegrees || !IsFinite(axis))
            {
                return Vector3.zero;
            }

            // ω = axis · θ / Δt, with θ converted from degrees to radians.
            return axis.normalized * (angleDegrees * Mathf.Deg2Rad / deltaTime);
        }

        /// <summary>
        /// Blend factor for a first-order low-pass filter, <c>y += α (x − y)</c>, that behaves the same at any
        /// frame rate.
        /// </summary>
        /// <remarks>
        /// α = 1 − exp(−Δt/τ) is the exact discretization of the continuous filter dy/dt = (x − y)/τ for an input
        /// held constant over the step. Two short steps therefore give exactly the same result as one long step,
        /// which a fixed α (for example 0.1 per frame) would not.
        /// </remarks>
        /// <param name="deltaTime">Step length in seconds. Non-positive values return 0 (no change).</param>
        /// <param name="timeConstant">Time constant τ in seconds. Non-positive values return 1 (no smoothing).</param>
        /// <returns>α in [0, 1].</returns>
        public static float LowPassAlpha(float deltaTime, float timeConstant)
        {
            if (!(deltaTime > 0f))
            {
                return 0f;
            }

            if (!(timeConstant > 0f))
            {
                return 1f;
            }

            return 1f - Mathf.Exp(-deltaTime / timeConstant);
        }

        /// <summary>
        /// One step of an attack/release envelope follower: it moves towards a rising input with time constant
        /// <paramref name="attackTimeConstant"/> and towards a falling input with the (usually longer)
        /// <paramref name="releaseTimeConstant"/>.
        /// </summary>
        /// <remarks>
        /// This is the standard peak-follower used in audio compressors. Applied to tank agitation it reacts within
        /// a few frames to a shake but decays slowly afterwards, so a stress value driven by it does not flicker
        /// when the raw acceleration oscillates through zero.
        /// </remarks>
        /// <param name="current">The envelope value after the previous step.</param>
        /// <param name="input">The raw signal this step.</param>
        /// <param name="deltaTime">Step length in seconds.</param>
        /// <param name="attackTimeConstant">Time constant (s) used while the input is above the envelope.</param>
        /// <param name="releaseTimeConstant">Time constant (s) used while the input is below the envelope.</param>
        /// <returns>The new envelope value.</returns>
        public static float Envelope(float current, float input, float deltaTime, float attackTimeConstant,
            float releaseTimeConstant)
        {
            float timeConstant = input > current ? attackTimeConstant : releaseTimeConstant;
            return current + LowPassAlpha(deltaTime, timeConstant) * (input - current);
        }

        /// <summary>True when every component of <paramref name="v"/> is a finite number (not NaN or ±∞).</summary>
        public static bool IsFinite(Vector3 v)
        {
            return float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        }

        /// <summary>
        /// Unit-length copy of <paramref name="q"/>; identity if <paramref name="q"/> is zero or not finite.
        /// </summary>
        public static Quaternion Normalize(Quaternion q)
        {
            float lengthSquared = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (!(lengthSquared > 1e-12f) || !float.IsFinite(lengthSquared))
            {
                return Quaternion.identity;
            }

            float inverseLength = 1f / Mathf.Sqrt(lengthSquared);
            return new Quaternion(q.x * inverseLength, q.y * inverseLength, q.z * inverseLength, q.w * inverseLength);
        }
    }
}
