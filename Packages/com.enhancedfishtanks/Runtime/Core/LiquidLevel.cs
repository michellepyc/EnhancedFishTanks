using System;
using UnityEngine;

namespace EnhancedFishtanks
{
    /// <summary>
    /// How much liquid a container holds and where it sits: the volume (the one source of truth), the fill fraction
    /// it corresponds to, and, for the container's current orientation, the volume-preserving rest level, the lowest
    /// and highest levels of the container, and the largest air gap the liquid could float up by.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Levels are measured along u, world up seen from the container (<see cref="UpLocal"/>): the liquid at rest fills
    /// the region u·p ≤ <see cref="RestLevel"/> holding exactly <see cref="Volume"/>, whatever the tilt.
    /// </para>
    /// <para>
    /// The volume is kept in double precision. Authoring sets a fill fraction (<see cref="SetFill01"/>), which is
    /// turned into a volume with the shape at the next <see cref="Update"/>; pouring adds and removes exact volumes
    /// (<see cref="Add"/>, <see cref="Remove"/>), so many small additions to a big tank are not lost to rounding.
    /// Solves are cached and redone only when the orientation (by more than 0.01°), the shape or the volume changes.
    /// Plain C#, no Unity objects: EditMode-testable, and nothing is allocated after construction.
    /// </para>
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

        /// <summary>
        /// The largest gap under floating liquid (m): when its top reaches the container's highest point, i.e. the
        /// gap holds all the air.
        /// </summary>
        public double MaxGap { get; private set; }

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
            MaxGap = Math.Max(shape.SolveLevel(UpLocal, shape.VolumeBelow(UpLocal, max) - _volume) - min, 0.0);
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

        /// <summary>
        /// Places the liquid with its underside <paramref name="gap"/> above the lowest point: the levels of its
        /// underside and of its rest surface, with the container volume between them equal to the liquid's.
        /// </summary>
        public void Place(double gap, out double bottom, out double surface)
        {
            if (gap > 0.0)
            {
                bottom = LevelMin + gap;
                surface = SolveLevel(VolumeBelow(bottom) + _volume);
            }
            else
            {
                bottom = LevelMin;
                surface = RestLevel;
            }
        }

        private void SetVolume(double volume)
        {
            _volume = Math.Min(Math.Max(volume, 0.0), _shape.MaximumVolume);
            _fill01 = _shape.FillForVolume(_volume);
            _volumeFromFill = false;
        }
    }
}
