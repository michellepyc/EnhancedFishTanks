// Where the liquid sits: FillMath solves the level that keeps the volume in a tilted container, and
// LiquidLevel holds the amount of liquid and the solved level for one container. Physics.md §1.

using System;
using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// Volume-preserving fill: where the liquid's level surface must sit in a tilted container so that it encloses
    /// the same volume as when the container is upright.
    /// </summary>
    /// <remarks>
    /// In the container's local frame world up is a unit vector u and the liquid fills u·p ≤ L; the level L is found
    /// by bisection on the exact volume V(L). Double precision inside. Method: Physics.md §7.
    /// </remarks>
    public static class FillMath
    {
        /// <summary>Slices along a lathed container's axis.</summary>
        public const int LatheSlices = 64;

        /// <summary>Bisection steps: halves the bracket 40 times (to ~10⁻¹² of the container size).</summary>
        public const int Iterations = 40;

        // Components of u below this are treated as zero (the plane is parallel to that box axis).
        private const double ZeroComponent = 1e-6;

        /// <summary>
        /// Volume (m³) of the box [−h, h] (centred at the origin) on the side u·p ≤ <paramref name="level"/>.
        /// </summary>
        public static double BoxVolumeBelow(Vector3 halfExtents, Vector3 upLocal, double level)
        {
            // Reflecting an axis maps the box onto itself, so only |uᵢ| matters.
            double ux = System.Math.Abs((double)upLocal.x);
            double uy = System.Math.Abs((double)upLocal.y);
            double uz = System.Math.Abs((double)upLocal.z);
            double hx = halfExtents.x;
            double hy = halfExtents.y;
            double hz = halfExtents.z;

            // Collect the axes the plane actually varies along; the others contribute their full length.
            double scale = 1.0;
            int count = 0;
            double u0 = 0, u1 = 0, u2 = 0, h0 = 0, h1 = 0, h2 = 0;
            Collect(ux, hx, ref count, ref scale, ref u0, ref u1, ref u2, ref h0, ref h1, ref h2);
            Collect(uy, hy, ref count, ref scale, ref u0, ref u1, ref u2, ref h0, ref h1, ref h2);
            Collect(uz, hz, ref count, ref scale, ref u0, ref u1, ref u2, ref h0, ref h1, ref h2);

            switch (count)
            {
                case 0:
                    return level >= 0.0 ? scale : 0.0;
                case 1:
                    // Interval [−h, h] below u·x ≤ L.
                    return scale * Clamp(level / u0 + h0, 0.0, 2.0 * h0);
                case 2:
                {
                    // Rectangle: A = Σ ±max(0, L − u·v)² / (2u₀u₁) over its corners (+ for 0 or 2 upper bounds).
                    double sum = 0.0;
                    for (int i = 0; i < 4; i++)
                    {
                        double s0 = (i & 1) == 0 ? -1.0 : 1.0;
                        double s1 = (i & 2) == 0 ? -1.0 : 1.0;
                        double t = level - (u0 * s0 * h0 + u1 * s1 * h1);
                        double sign = ((i & 1) ^ ((i >> 1) & 1)) == 0 ? 1.0 : -1.0;
                        sum += sign * Ramp(t) * Ramp(t);
                    }

                    return scale * Clamp(sum / (2.0 * u0 * u1), 0.0, 4.0 * h0 * h1);
                }

                default:
                {
                    // Box: V = Σ (−1)^(upper bounds) max(0, L − u·v)³ / (6u₀u₁u₂) over its eight corners.
                    double sum = 0.0;
                    for (int i = 0; i < 8; i++)
                    {
                        double s0 = (i & 1) == 0 ? -1.0 : 1.0;
                        double s1 = (i & 2) == 0 ? -1.0 : 1.0;
                        double s2 = (i & 4) == 0 ? -1.0 : 1.0;
                        double t = level - (u0 * s0 * h0 + u1 * s1 * h1 + u2 * s2 * h2);
                        int uppers = (i & 1) + ((i >> 1) & 1) + ((i >> 2) & 1);
                        double r = Ramp(t);
                        sum += (uppers % 2 == 0 ? 1.0 : -1.0) * r * r * r;
                    }

                    return Clamp(sum / (6.0 * u0 * u1 * u2), 0.0, 8.0 * h0 * h1 * h2);
                }
            }
        }

        /// <summary>
        /// Lowest and highest values of u·p over the box: ∓(|uₓ|hₓ + |u_y|h_y + |u_z|h_z).
        /// </summary>
        public static void BoxLevelRange(Vector3 halfExtents, Vector3 upLocal, out double min, out double max)
        {
            max = System.Math.Abs((double)upLocal.x) * halfExtents.x + System.Math.Abs((double)upLocal.y) * halfExtents.y +
                  System.Math.Abs((double)upLocal.z) * halfExtents.z;
            min = -max;
        }

        /// <summary>
        /// Volume (m³) of the lathed container (radii bottom → top, height H, floor at y = 0) on the side
        /// u·p ≤ <paramref name="level"/>.
        /// </summary>
        public static double LatheVolumeBelow(float[] radii, float height, Vector3 upLocal, double level)
        {
            double uy = upLocal.y;
            // In-plane strength of the cut across each disc: the horizontal part of u.
            double across = System.Math.Sqrt((double)upLocal.x * upLocal.x + (double)upLocal.z * upLocal.z);
            double slice = (double)height / LatheSlices;
            double volume = 0.0;

            for (int k = 0; k < LatheSlices; k++)
            {
                double y0 = k * slice;
                double y1 = y0 + slice;
                double radius = LatheMath.RadiusAt(radii, height, (float)(y0 + 0.5 * slice));

                if (across < 1e-9)
                {
                    // Container upright (or upside down): each disc is entirely below or above; integrate the part of
                    // the slice with uy·y ≤ L exactly.
                    double below = BelowLength(y0, y1, uy, level);
                    volume += below * System.Math.PI * radius * radius;
                    continue;
                }

                // In the disc, the cut is the line s ≤ (L − uy·y)/across, with s along the horizontal part of u.
                double s0 = (level - uy * y0) / across;
                double s1 = (level - uy * y1) / across;
                double ds = s1 - s0;
                if (System.Math.Abs(ds) < 1e-9 * radius)
                {
                    // The cut barely changes across the slice (container on its side): midpoint value is exact enough.
                    volume += SegmentArea(radius, 0.5 * (s0 + s1)) * slice;
                }
                else
                {
                    // ∫A(s(y)) dy = (G(s1) − G(s0)) / (ds/dy), G the antiderivative of the segment area.
                    volume += (SegmentIntegral(radius, s1) - SegmentIntegral(radius, s0)) / ds * slice;
                }
            }

            return System.Math.Max(volume, 0.0);
        }

        /// <summary>
        /// Lowest and highest values of u·p over the lathed container: per profile sample y, the disc spans
        /// uy·y ∓ |u_horizontal|·R(y); the profile is piecewise linear, so the extremes lie on the samples.
        /// </summary>
        public static void LatheLevelRange(float[] radii, float height, Vector3 upLocal, out double min, out double max)
        {
            double uy = upLocal.y;
            double across = System.Math.Sqrt((double)upLocal.x * upLocal.x + (double)upLocal.z * upLocal.z);
            min = double.MaxValue;
            max = double.MinValue;
            int last = radii.Length - 1;
            for (int i = 0; i <= last; i++)
            {
                double y = (double)height * i / last;
                double centre = uy * y;
                double spread = across * radii[i];
                min = System.Math.Min(min, centre - spread);
                max = System.Math.Max(max, centre + spread);
            }
        }

        /// <summary>
        /// The level L at which the box holds <paramref name="targetVolume"/> below its surface (bisection).
        /// </summary>
        public static double SolveBoxLevel(Vector3 halfExtents, Vector3 upLocal, double targetVolume)
        {
            BoxLevelRange(halfExtents, upLocal, out double low, out double high);
            for (int i = 0; i < Iterations; i++)
            {
                double middle = 0.5 * (low + high);
                if (BoxVolumeBelow(halfExtents, upLocal, middle) < targetVolume)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            return 0.5 * (low + high);
        }

        /// <summary>
        /// The level L at which the lathed container holds <paramref name="targetVolume"/> below its surface
        /// (bisection).
        /// </summary>
        public static double SolveLatheLevel(float[] radii, float height, Vector3 upLocal, double targetVolume)
        {
            LatheLevelRange(radii, height, upLocal, out double low, out double high);
            for (int i = 0; i < Iterations; i++)
            {
                double middle = 0.5 * (low + high);
                if (LatheVolumeBelow(radii, height, upLocal, middle) < targetVolume)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            return 0.5 * (low + high);
        }

        /// <summary>
        /// Area of a disc of radius R on the side x′ ≤ s of a line at signed distance s from its centre:
        /// A(s) = R²·acos(−s/R) + s·√(R² − s²) (0 below −R, πR² above R).
        /// </summary>
        public static double SegmentArea(double radius, double s)
        {
            if (s <= -radius)
            {
                return 0.0;
            }

            if (s >= radius)
            {
                return System.Math.PI * radius * radius;
            }

            return radius * radius * System.Math.Acos(-s / radius) + s * System.Math.Sqrt(radius * radius - s * s);
        }

        /// <summary>
        /// Antiderivative of <see cref="SegmentArea"/> in s, zero at s = −R:
        /// G(s) = R²·s·acos(−s/R) + R²·√(R² − s²) − (R² − s²)^(3/2)/3, continued linearly (slope πR²) beyond R.
        /// </summary>
        public static double SegmentIntegral(double radius, double s)
        {
            if (s <= -radius)
            {
                return 0.0;
            }

            double r2 = radius * radius;
            if (s >= radius)
            {
                return System.Math.PI * r2 * radius + System.Math.PI * r2 * (s - radius);
            }

            double rest = r2 - s * s;
            return r2 * s * System.Math.Acos(-s / radius) + r2 * System.Math.Sqrt(rest) - rest * System.Math.Sqrt(rest) / 3.0;
        }

        /// <summary>
        /// Height along the container's local Y axis where that axis crosses the level plane u·p = level:
        /// y = level / u_y, clamped to [<paramref name="min"/>, <paramref name="max"/>]. When the container lies
        /// almost on its side (|u_y| small) the axis barely crosses the surface, so <paramref name="fallback"/> is used.
        /// </summary>
        public static float AxisCrossingHeight(double level, Vector3 upLocal, float min, float max, float fallback)
        {
            if (Mathf.Abs(upLocal.y) < 0.05f)
            {
                return Mathf.Clamp(fallback, min, max);
            }

            return Mathf.Clamp((float)(level / upLocal.y), min, max);
        }

        /// <summary>
        /// How far a line from <paramref name="pointLocal"/> along ±<paramref name="directionLocal"/> runs before it
        /// leaves the box [−h, h] (local space, unit direction): <paramref name="forward"/> along +d,
        /// <paramref name="backward"/> along −d. On a level plane this is the free surface's chord through the point.
        /// </summary>
        public static void BoxChord(Vector3 halfExtents, Vector3 pointLocal, Vector3 directionLocal, out float forward,
            out float backward)
        {
            forward = float.MaxValue;
            backward = float.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                float d = directionLocal[i];
                if (Mathf.Abs(d) < 1e-6f)
                {
                    continue;
                }

                float h = halfExtents[i];
                float p = Mathf.Clamp(pointLocal[i], -h, h);
                // Moving forward the face ahead is at +h (d > 0) or −h (d < 0); moving backward, the opposite face.
                forward = Mathf.Min(forward, d > 0f ? (h - p) / d : (h + p) / -d);
                backward = Mathf.Min(backward, d > 0f ? (h + p) / d : (h - p) / -d);
            }

            forward = Mathf.Max(forward == float.MaxValue ? 0f : forward, 0f);
            backward = Mathf.Max(backward == float.MaxValue ? 0f : backward, 0f);
        }

        /// <summary>
        /// Half-chord of a circular cylinder of radius R (axis = local Y) along a unit direction through its axis:
        /// R / √(1 − d_y²). A level plane cuts a tilted cylinder in an ellipse; this is its semi-axis along d.
        /// </summary>
        public static float CylinderHalfChord(float radius, Vector3 directionLocal)
        {
            float horizontal = Mathf.Sqrt(Mathf.Max(1f - directionLocal.y * directionLocal.y, 1e-4f));
            return radius / horizontal;
        }

        /// <summary>Length of [y0, y1] where uy·y ≤ L.</summary>
        private static double BelowLength(double y0, double y1, double uy, double level)
        {
            if (System.Math.Abs(uy) < 1e-12)
            {
                return level >= 0.0 ? y1 - y0 : 0.0;
            }

            double crossing = level / uy;
            return uy > 0.0
                ? Clamp(crossing, y0, y1) - y0
                : y1 - Clamp(crossing, y0, y1);
        }

        private static void Collect(double u, double h, ref int count, ref double scale, ref double u0, ref double u1,
            ref double u2, ref double h0, ref double h1, ref double h2)
        {
            if (u < ZeroComponent)
            {
                scale *= 2.0 * h;
                return;
            }

            switch (count)
            {
                case 0: u0 = u; h0 = h; break;
                case 1: u1 = u; h1 = h; break;
                default: u2 = u; h2 = h; break;
            }

            count++;
        }

        private static double Ramp(double t)
        {
            return t > 0.0 ? t : 0.0;
        }

        private static double Clamp(double value, double min, double max)
        {
            return value < min ? min : (value > max ? max : value);
        }
    }

    /// <summary>
    /// How much liquid a container holds and where it sits: the volume (the one source of truth), the fill fraction
    /// it corresponds to, and, for the container's current orientation, the volume-preserving rest level and the lowest
    /// and highest levels of the container.
    /// </summary>
    /// <remarks>
    /// Levels are measured along <see cref="UpLocal"/>: at rest the liquid fills u·p ≤ <see cref="RestLevel"/>. The
    /// volume is a double so many small pours are not lost to rounding; a fill fraction set with
    /// <see cref="SetFill01"/> becomes a volume at the next <see cref="Update"/>. Solves are cached until the
    /// orientation (by more than 0.01°), the shape or the volume changes.
    /// </remarks>
    public sealed class LiquidLevel
    {
        private ContainerShape _shape;
        private bool _hasShape;
        private double _volume;
        private float _fill01;
        private bool _volumeFromFill = true;
        private bool _volumeStale = true;

        private bool _hasCache;
        private Quaternion _cachedRotation;
        private Vector3 _cachedShapeKey;
        private double _cachedVolume;

        /// <summary>The shape given to the last <see cref="Update"/>.</summary>
        public ContainerShape Shape => _shape;

        /// <summary>World up in the container's local space, for the last <see cref="Update"/>.</summary>
        public Vector3 UpLocal { get; private set; } = Vector3.up;

        /// <summary>Volume of liquid (m³). Before the first <see cref="Update"/> after a fill was set, still 0.</summary>
        public double Volume => _volume;

        /// <summary>The fill fraction of the upright container holding <see cref="Volume"/>.</summary>
        public float Fill01 => _fill01;

        /// <summary>Everything the container holds (m³), for the last shape.</summary>
        public double MaximumVolume => _hasShape ? _shape.MaximumVolume : 0.0;

        /// <summary>The level of the resting surface (m along <see cref="UpLocal"/>).</summary>
        public double RestLevel { get; private set; }

        /// <summary>The container's lowest level along <see cref="UpLocal"/>.</summary>
        public double LevelMin { get; private set; }

        /// <summary>The container's highest level along <see cref="UpLocal"/>.</summary>
        public double LevelMax { get; private set; }

        /// <summary>Sets the fill fraction (0–1) of the upright container; the volume follows at the next update.</summary>
        public void SetFill01(float fill01)
        {
            _fill01 = Mathf.Clamp01(fill01);
            _volumeFromFill = true;
            _volumeStale = true;
            if (_hasShape)
            {
                _volume = _shape.UprightVolume(_fill01);
                _volumeStale = false;
            }
        }

        /// <summary>
        /// Adds up to <paramref name="volume"/> (m³), as much as fits. Returns the volume taken. Needs a shape (an
        /// <see cref="Update"/> first); returns 0 before.
        /// </summary>
        public double Add(double volume)
        {
            if (!(volume > 0.0) || !_hasShape)
            {
                return 0.0;
            }

            double taken = Math.Min(volume, Math.Max(_shape.MaximumVolume - _volume, 0.0));
            SetVolume(_volume + taken);
            return taken;
        }

        /// <summary>Removes up to <paramref name="volume"/> (m³), down to empty. Returns the volume removed.</summary>
        public double Remove(double volume)
        {
            if (!(volume > 0.0) || !_hasShape)
            {
                return 0.0;
            }

            double removed = Math.Min(volume, _volume);
            SetVolume(_volume - removed);
            return removed;
        }

        /// <summary>
        /// Takes the container's current orientation and shape, and re-solves the rest level, level range and
        /// largest gap if anything changed since the last solve.
        /// </summary>
        public void Update(Quaternion rotation, in ContainerShape shape)
        {
            bool shapeChanged = !_hasShape || shape.Key != _shape.Key;
            _shape = shape;
            _hasShape = true;
            if (_volumeFromFill && (_volumeStale || shapeChanged))
            {
                // An authored fill fraction stays a fraction of whatever shape the container has.
                _volume = shape.UprightVolume(_fill01);
                _volumeStale = false;
            }
            else if (shapeChanged)
            {
                // A shape edited smaller keeps what still fits.
                _volume = Math.Min(_volume, shape.MaximumVolume);
            }

            if (_hasCache && _cachedShapeKey == shape.Key && _cachedVolume == _volume &&
                Quaternion.Angle(rotation, _cachedRotation) < 0.01f)
            {
                return;
            }

            UpLocal = Quaternion.Inverse(rotation) * Vector3.up;
            shape.LevelRange(UpLocal, out double min, out double max);
            LevelMin = min;
            LevelMax = max;
            RestLevel = shape.SolveLevel(UpLocal, _volume);
            _hasCache = true;
            _cachedRotation = rotation;
            _cachedShapeKey = shape.Key;
            _cachedVolume = _volume;
        }

        /// <summary>Container volume (m³) on the side u·p ≤ <paramref name="level"/>, for the current pose.</summary>
        public double VolumeBelow(double level)
        {
            return _hasShape ? _shape.VolumeBelow(UpLocal, level) : 0.0;
        }

        /// <summary>The level with <paramref name="volume"/> (m³) of the container below it, for the current pose.</summary>
        public double SolveLevel(double volume)
        {
            return _hasShape ? _shape.SolveLevel(UpLocal, volume) : 0.0;
        }

        /// <summary>
        /// Resting liquid above <paramref name="level"/> (m³): what would run out over an edge at that level.
        /// </summary>
        public double LiquidAbove(double level)
        {
            return level >= RestLevel ? 0.0 : Math.Max(VolumeBelow(RestLevel) - VolumeBelow(level), 0.0);
        }

        private void SetVolume(double volume)
        {
            _volume = Math.Min(Math.Max(volume, 0.0), _shape.MaximumVolume);
            _fill01 = _shape.FillForVolume(_volume);
            _volumeFromFill = false;
        }
    }
}
