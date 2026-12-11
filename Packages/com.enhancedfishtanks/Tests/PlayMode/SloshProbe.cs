using System.Collections;
using EnhancedFishtanks.Liquid;
using UnityEngine;

namespace EnhancedFishtanks.Tests
{
    /// <summary>
    /// Measures a <see cref="LiquidSlosh"/> from the outside, through its public surface only: the mean slope, the
    /// highest point of the wavy surface, and how fast the first mode swings.
    /// </summary>
    internal static class SloshProbe
    {
        // Samples per side of the grid PeakRise checks the surface on.
        private const int GridSamples = 9;

        /// <summary>Mean surface slope along world X of an upright container: n ∝ up − s_x·x̂ − s_z·ẑ.</summary>
        public static float SlopeX(LiquidSlosh slosh)
        {
            Vector3 normal = slosh.SurfaceNormal;
            return -normal.x / normal.y;
        }

        /// <summary>Mean surface slope along world Z of an upright container.</summary>
        public static float SlopeZ(LiquidSlosh slosh)
        {
            Vector3 normal = slosh.SurfaceNormal;
            return -normal.z / normal.y;
        }

        /// <summary>
        /// Largest height (m) of the wavy surface above or below the rest level, sampled on a grid over the free
        /// surface (its frame and centre as published for the shaders).
        /// </summary>
        public static float PeakRise(LiquidSlosh slosh)
        {
            Vector4 frame = slosh.SurfaceFrame;
            Vector4 centre = slosh.SurfaceCentre;
            var axisX = new Vector3(frame.x, 0f, frame.y);
            var axisZ = new Vector3(-frame.y, 0f, frame.x);
            var origin = new Vector3(centre.x, slosh.SurfacePoint.y, centre.y);
            float peak = 0f;
            for (int i = 0; i < GridSamples; i++)
            {
                float s = (2f * i / (GridSamples - 1) - 1f) * frame.z;
                for (int j = 0; j < GridSamples; j++)
                {
                    float t = (2f * j / (GridSamples - 1) - 1f) * frame.w;
                    peak = Mathf.Max(peak, Mathf.Abs(slosh.SurfaceHeightOffset(origin + axisX * s + axisZ * t)));
                }
            }

            return peak;
        }

        /// <summary>
        /// Measures the angular frequency (rad/s) of the first X mode over <paramref name="seconds"/> of free
        /// swinging, from the times its amplitude crosses zero (interpolated between frames), and writes it to
        /// <paramref name="result"/>[0]. Steps game time at a fixed 1/240 s so the sampling does not depend on the
        /// editor's frame rate; the caller resets <see cref="Time.captureDeltaTime"/>.
        /// </summary>
        public static IEnumerator MeasureFrequency(LiquidSlosh slosh, float seconds, float[] result)
        {
            Time.captureDeltaTime = 1f / 240f;
            float previous = slosh.ModeAmplitudesX.x;
            float previousTime = Time.time;
            float firstCrossing = -1f;
            float lastCrossing = -1f;
            int crossings = 0;
            float end = Time.time + seconds;
            while (Time.time < end)
            {
                yield return null;
                float amplitude = slosh.ModeAmplitudesX.x;
                float now = Time.time;
                if (previous != 0f && Mathf.Sign(amplitude) != Mathf.Sign(previous))
                {
                    float crossing = previousTime + (now - previousTime) * previous / (previous - amplitude);
                    if (crossings == 0)
                    {
                        firstCrossing = crossing;
                    }

                    lastCrossing = crossing;
                    crossings++;
                }

                previous = amplitude;
                previousTime = now;
            }

            // Successive crossings are half a period apart: ω = π / (half period).
            result[0] = crossings >= 2 ? Mathf.PI * (crossings - 1) / (lastCrossing - firstCrossing) : 0f;
        }
    }
}
