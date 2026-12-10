using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// The inner shape of a container as the volume solvers see it: either a box centred on its origin, or a lathed
    /// shape (radius samples up an axis from 0 to its height). Pure data plus thin wrappers over <see cref="FillMath"/>.
    /// </summary>
    /// <remarks>
    /// Levels are measured along a unit direction u in the container's local space (world up seen from the
    /// container): the region u·p ≤ level. <see cref="Key"/> changes whenever the shape does, so callers can cache
    /// solves; a lathe's key uses its height and widest radius, enough to notice a profile edit.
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
}
