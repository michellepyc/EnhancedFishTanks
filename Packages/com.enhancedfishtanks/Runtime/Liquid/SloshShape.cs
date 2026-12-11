using EnhancedFishtanks.Containers;
using EnhancedFishtanks.Tank;
using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// The free surface's own frame for one frame: two horizontal slosh axes, the surface's half-width along each
    /// (its chord: a tilted box's surface is longer than the box), the centre of those chords, the point where the
    /// container's axis crosses the surface, and a lathed container's surface radius there.
    /// </summary>
    internal struct FreeSurface
    {
        public Vector3 AxisX;
        public Vector3 AxisZ;
        public float HalfX;
        public float HalfZ;
        public Vector3 Centre;
        public Vector3 AxisPoint;
        public float Radius;
    }

    /// <summary>
    /// Everything <see cref="LiquidSlosh"/> needs that differs between a box tank and a lathed container (cup,
    /// bottle): the shape for the volume solvers, the free surface's frame, and which sloshing modes it has.
    /// </summary>
    internal abstract class SloshShape
    {
        /// <summary>The shape for the container on <paramref name="owner"/>, or null if it has none.</summary>
        public static SloshShape For(Component owner)
        {
            // Unity's == null, so a missing component in the editor also counts as missing.
            var lathe = owner.GetComponent<LatheTankVolume>();
            if (lathe != null)
            {
                return new LatheSloshShape(lathe);
            }

            var box = owner.GetComponent<BoxTankVolume>();
            return box != null ? new BoxSloshShape(box) : null;
        }

        /// <summary>The container's transform; levels are measured from its origin along world up.</summary>
        public abstract Transform Transform { get; }

        /// <summary>World centre of the inner shape (for gizmos).</summary>
        public abstract Vector3 Centre { get; }

        /// <summary>Widest horizontal size of the inner shape (m, for gizmos).</summary>
        public abstract float Footprint { get; }

        /// <summary>The inner shape for the volume solvers.</summary>
        public abstract ContainerShape VolumeShape();

        /// <summary>
        /// The free surface at <paramref name="level"/> (measured along world up from the container's origin) for
        /// the slosh axes <paramref name="axisX"/> and <paramref name="axisZ"/>.
        /// </summary>
        public FreeSurface Frame(double level, Vector3 upLocal, Vector3 axisX, Vector3 axisZ)
        {
            Transform container = Transform;
            Quaternion toLocal = Quaternion.Inverse(container.rotation);
            Vector3 axisPoint = AxisCrossing(level, upLocal, out float radius);
            Chord(axisPoint, radius, toLocal * axisX, out float forwardX, out float backwardX);
            Chord(axisPoint, radius, toLocal * axisZ, out float forwardZ, out float backwardZ);

            var surface = new FreeSurface
            {
                AxisX = axisX,
                AxisZ = axisZ,
                HalfX = Mathf.Max(0.5f * (forwardX + backwardX), 1e-3f),
                HalfZ = Mathf.Max(0.5f * (forwardZ + backwardZ), 1e-3f),
                // Volumes ignore scale, so the axis point is placed by position and rotation only.
                AxisPoint = container.position + container.rotation * axisPoint,
                Radius = radius
            };
            // Chord midpoints: off the axis point when a tilted box's faces cut the surface unevenly.
            surface.Centre = surface.AxisPoint + axisX * (0.5f * (forwardX - backwardX)) +
                             axisZ * (0.5f * (forwardZ - backwardZ));
            return surface;
        }

        /// <summary>Length (m) of the surface the modes live on, along X or Z.</summary>
        public abstract float ModeLength(in FreeSurface surface, bool alongX);

        /// <summary>
        /// Sets this frame's frequency, viscous damping and forcing of every mode on <paramref name="axis"/>.
        /// </summary>
        /// <param name="length">Mode length along the axis (m).</param>
        /// <param name="breadth">Mode length across it (m).</param>
        /// <param name="depth">Liquid depth (m).</param>
        /// <param name="viscosity">Kinematic viscosity ν (m²/s).</param>
        public abstract void UpdateModes(SloshAxis axis, float length, float breadth, float depth, float viscosity);

        /// <summary>Largest |ψ| of mode <paramref name="index"/> anywhere on the surface.</summary>
        public abstract float ShapeMaximum(int index);

        /// <summary>Wavenumber (1/m) of mode <paramref name="index"/> along an axis of the given mode length.</summary>
        public abstract float Wavenumber(float length, int index);

        /// <summary>Mean surface slope per unit amplitude of mode <paramref name="index"/>.</summary>
        public abstract float MeanSlopeFactor(float length, int index);

        /// <summary>
        /// Height (m) of the modal surface at (<paramref name="s"/>, <paramref name="t"/>) along the surface's axes
        /// from its centre, for the displayed amplitudes.
        /// </summary>
        public abstract float Height(in FreeSurface surface, Vector4 modesX, Vector4 modesZ, float s, float t);

        /// <summary>Local point where the container's axis crosses the level, and the surface radius there.</summary>
        protected abstract Vector3 AxisCrossing(double level, Vector3 upLocal, out float radius);

        /// <summary>How far the surface reaches from the axis point forwards and backwards along a direction.</summary>
        protected abstract void Chord(Vector3 axisPoint, float radius, Vector3 directionLocal, out float forward,
            out float backward);
    }

    /// <summary>A box tank: cosine modes over the surface's chords (<see cref="BoxModes"/>).</summary>
    internal sealed class BoxSloshShape : SloshShape
    {
        private readonly BoxTankVolume _box;

        public BoxSloshShape(BoxTankVolume box)
        {
            _box = box;
        }

        public override Transform Transform => _box.transform;

        public override Vector3 Centre => _box.transform.position;

        public override float Footprint => Mathf.Max(_box.InnerSize.x, _box.InnerSize.z);

        public override ContainerShape VolumeShape()
        {
            return ContainerShape.Box(_box.HalfExtents);
        }

        public override float ModeLength(in FreeSurface surface, bool alongX)
        {
            return 2f * (alongX ? surface.HalfX : surface.HalfZ);
        }

        public override void UpdateModes(SloshAxis axis, float length, float breadth, float depth, float viscosity)
        {
            for (int i = 0; i < axis.Count; i++)
            {
                int m = BoxModes.ModeNumber(i);
                float k = BoxModes.Wavenumber(length, m);
                float frequency = SloshMath.ModeFrequency(SloshMath.Gravity, k, depth);
                // Wall and bottom boundary layer (Keulegan) plus bulk dissipation.
                float damping = SloshDamping.BoxWalls(viscosity, length, breadth, depth, frequency, m) +
                                SloshDamping.Bulk(viscosity, k, frequency);
                axis.SetMode(i, frequency, damping, BoxModes.ForcingCoefficient(length, m, depth));
            }
        }

        public override float ShapeMaximum(int index)
        {
            return 1f;
        }

        public override float Wavenumber(float length, int index)
        {
            return BoxModes.Wavenumber(length, BoxModes.ModeNumber(index));
        }

        public override float MeanSlopeFactor(float length, int index)
        {
            return BoxModes.MeanSlopeFactor(length, BoxModes.ModeNumber(index));
        }

        public override float Height(in FreeSurface surface, Vector4 modesX, Vector4 modesZ, float s, float t)
        {
            float lengthX = 2f * surface.HalfX;
            float lengthZ = 2f * surface.HalfZ;
            float height = 0f;
            for (int i = 0; i < SloshMath.ModesPerAxis; i++)
            {
                int m = BoxModes.ModeNumber(i);
                height += modesX[i] * BoxModes.Shape(lengthX, m, s) + modesZ[i] * BoxModes.Shape(lengthZ, m, t);
            }

            return height;
        }

        protected override Vector3 AxisCrossing(double level, Vector3 upLocal, out float radius)
        {
            Vector3 half = _box.HalfExtents;
            radius = 0f;
            return new Vector3(0f, FillMath.AxisCrossingHeight(level, upLocal, -half.y, half.y, 0f), 0f);
        }

        protected override void Chord(Vector3 axisPoint, float radius, Vector3 directionLocal, out float forward,
            out float backward)
        {
            FillMath.BoxChord(_box.HalfExtents, axisPoint, directionLocal, out forward, out backward);
        }
    }

    /// <summary>
    /// A lathed container: cylinder modes (<see cref="CylinderModes"/>) with the radius of the free surface, so a
    /// bottle filled into its shoulder sloshes with the narrower surface's faster modes.
    /// </summary>
    internal sealed class LatheSloshShape : SloshShape
    {
        private readonly LatheTankVolume _lathe;
        // The profile's radius samples, refilled by VolumeShape (nothing allocated per frame).
        private readonly float[] _radii = new float[LatheProfile.SampleCount];

        public LatheSloshShape(LatheTankVolume lathe)
        {
            _lathe = lathe;
        }

        public override Transform Transform => _lathe.transform;

        public override Vector3 Centre =>
            _lathe.transform.position + _lathe.transform.rotation * new Vector3(0f, 0.5f * _lathe.Height, 0f);

        public override float Footprint => 2f * _lathe.MaxRadius;

        public override ContainerShape VolumeShape()
        {
            _lathe.CopyRadii(_radii);
            return ContainerShape.Lathe(_radii, _lathe.Height);
        }

        public override float ModeLength(in FreeSurface surface, bool alongX)
        {
            // The modes live on a circle of the surface radius, the same along both axes.
            return 2f * Mathf.Max(surface.Radius, LatheMath.MinimumRadius);
        }

        public override void UpdateModes(SloshAxis axis, float length, float breadth, float depth, float viscosity)
        {
            float radius = 0.5f * length;
            // Every mode reuses the first mode's wall damping (APPROXIMATION) plus its own bulk damping.
            float wallDamping = SloshDamping.CylinderWalls(viscosity, radius, depth);
            for (int i = 0; i < axis.Count; i++)
            {
                float k = CylinderModes.Wavenumber(radius, i);
                float frequency = SloshMath.ModeFrequency(SloshMath.Gravity, k, depth);
                axis.SetMode(i, frequency, wallDamping + SloshDamping.Bulk(viscosity, k, frequency),
                    CylinderModes.ForcingCoefficient(radius, i, depth));
            }
        }

        public override float ShapeMaximum(int index)
        {
            return CylinderModes.ShapeMaximum(index);
        }

        public override float Wavenumber(float length, int index)
        {
            return CylinderModes.Wavenumber(0.5f * length, index);
        }

        public override float MeanSlopeFactor(float length, int index)
        {
            return CylinderModes.MeanSlopeFactor(0.5f * length, index);
        }

        public override float Height(in FreeSurface surface, Vector4 modesX, Vector4 modesZ, float s, float t)
        {
            // A tilted lathe's level ellipse is mapped onto a circle of the surface radius.
            float radius = Mathf.Max(surface.Radius, LatheMath.MinimumRadius);
            float x = s * radius / surface.HalfX;
            float z = t * radius / surface.HalfZ;
            float height = 0f;
            for (int i = 0; i < SloshMath.ModesPerAxis; i++)
            {
                height += modesX[i] * CylinderModes.Shape(radius, i, x, z) +
                          modesZ[i] * CylinderModes.Shape(radius, i, z, x);
            }

            return height;
        }

        protected override Vector3 AxisCrossing(double level, Vector3 upLocal, out float radius)
        {
            float height = _lathe.Height;
            float y = FillMath.AxisCrossingHeight(level, upLocal, 0f, height, 0.5f * height);
            radius = LatheMath.RadiusAt(_radii, height, y);
            return new Vector3(0f, y, 0f);
        }

        protected override void Chord(Vector3 axisPoint, float radius, Vector3 directionLocal, out float forward,
            out float backward)
        {
            forward = backward = FillMath.CylinderHalfChord(radius, directionLocal);
        }
    }
}
