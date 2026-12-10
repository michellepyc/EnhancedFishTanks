using System.Collections.Generic;
using UnityEngine;

namespace EnhancedFishtanks.Liquid
{
    /// <summary>
    /// The particle plumbing shared by the spray (<see cref="LiquidSplash"/>) and the stream (<see cref="LiquidPour"/>):
    /// configures a <see cref="ParticleSystem"/> for script-driven liquid particles, emits them, reads them back once
    /// per frame into a preallocated buffer, ends the ones that are done, and optionally gives each particle a volume.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The system simulates in world space under gravity (airborne liquid leaves its container's motion behind), with
    /// no automatic emission and stretched billboards so fast particles read as streaks.
    /// </para>
    /// <para>
    /// The per-particle volume lives in the Custom1 stream, written only from script. Three ParticleSystem rules are
    /// kept here so callers cannot trip over them: the Custom Data module stays off (when on, it overwrites Custom1
    /// from its curves at every step); custom data is written after <see cref="ParticleSystem.SetParticles(ParticleSystem.Particle[], int)"/>
    /// (which resets it); and a particle is never ended with a zero lifetime (SetParticles would drop it there and
    /// shift the custom data out of line). It gets a lifetime shorter than any frame and size 0 instead. Particles
    /// without a volume are simply dropped by the next write.
    /// </para>
    /// </remarks>
    internal sealed class LiquidParticles
    {
        // Remaining lifetime of an ended particle (s): gone at the next simulation step.
        private const float EndingLifetime = 1e-5f;

        private readonly ParticleSystem _system;
        private readonly ParticleSystem.Particle[] _particles;
        private readonly List<Vector4> _volumes;

        /// <summary>
        /// Configures <paramref name="system"/> (and its renderer) for at most <paramref name="maxParticles"/> liquid
        /// particles living up to <paramref name="lifetime"/> s, stretched by speed (<paramref name="velocityScale"/>)
        /// and size (<paramref name="lengthScale"/>). With <paramref name="carriesVolume"/> each particle carries a
        /// volume (<see cref="Volume"/>).
        /// </summary>
        public LiquidParticles(ParticleSystem system, int maxParticles, float lifetime, float velocityScale,
            float lengthScale, bool carriesVolume)
        {
            _system = system;
            _particles = new ParticleSystem.Particle[maxParticles];
            _volumes = carriesVolume ? new List<Vector4>(maxParticles) : null;

            ParticleSystem.MainModule main = system.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.startLifetime = lifetime;
            main.gravityModifier = 1f;
            main.maxParticles = maxParticles;
            main.loop = true;

            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = false;
            ParticleSystem.CustomDataModule customData = system.customData;
            customData.enabled = false;

            var particleRenderer = system.GetComponent<ParticleSystemRenderer>();
            particleRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            particleRenderer.velocityScale = velocityScale;
            particleRenderer.lengthScale = lengthScale;

            if (!system.isPlaying)
            {
                system.Play();
            }
        }

        /// <summary>Particles alive in the system right now.</summary>
        public int AliveCount => _system.particleCount;

        /// <summary>Particles read by the last <see cref="Read"/>.</summary>
        public int Count { get; private set; }

        /// <summary>Emits one particle (world space).</summary>
        public void Emit(Vector3 position, Vector3 velocity, float size, Color color, float lifetime)
        {
            var emitParams = new ParticleSystem.EmitParams
            {
                position = position,
                velocity = velocity,
                startSize = size,
                startLifetime = lifetime,
                startColor = color,
                applyShapeToPosition = false
            };
            _system.Emit(emitParams, 1);
        }

        /// <summary>Reads the particles (and their volumes) into the buffer; returns <see cref="Count"/>.</summary>
        public int Read()
        {
            Count = _system.GetParticles(_particles);
            if (_volumes != null)
            {
                _system.GetCustomParticleData(_volumes, ParticleSystemCustomData.Custom1);
            }

            return Count;
        }

        /// <summary>Position of read particle <paramref name="i"/> (world).</summary>
        public Vector3 Position(int i)
        {
            return _particles[i].position;
        }

        /// <summary>Velocity of read particle <paramref name="i"/> (world).</summary>
        public Vector3 Velocity(int i)
        {
            return _particles[i].velocity;
        }

        /// <summary>Remaining lifetime of read particle <paramref name="i"/> (s).</summary>
        public float RemainingLifetime(int i)
        {
            return _particles[i].remainingLifetime;
        }

        /// <summary>True if read particle <paramref name="i"/> was ended and is waiting to be removed.</summary>
        public bool IsEnded(int i)
        {
            return _particles[i].remainingLifetime <= EndingLifetime;
        }

        /// <summary>Volume (m³) carried by read particle <paramref name="i"/>; 0 for one emitted since the last write.</summary>
        public float Volume(int i)
        {
            return _volumes != null ? _volumes[i].x : 0f;
        }

        /// <summary>Sets the volume (m³) carried by read particle <paramref name="i"/>.</summary>
        public void SetVolume(int i, float volume)
        {
            if (_volumes != null)
            {
                _volumes[i] = new Vector4(volume, 0f, 0f, 0f);
            }
        }

        /// <summary>
        /// Ends read particle <paramref name="i"/>: without volumes it is dropped by the next <see cref="Write"/>;
        /// with them it is hidden, carries nothing, and goes at the next simulation step (see the remarks).
        /// </summary>
        public void End(int i)
        {
            ParticleSystem.Particle particle = _particles[i];
            particle.remainingLifetime = _volumes != null ? EndingLifetime : 0f;
            particle.startSize = 0f;
            _particles[i] = particle;
            SetVolume(i, 0f);
        }

        /// <summary>Writes the read particles (and their volumes) back to the system.</summary>
        public void Write()
        {
            // Particles first: SetParticles resets the custom data of the particles it writes.
            _system.SetParticles(_particles, Count);
            if (_volumes != null)
            {
                _system.SetCustomParticleData(_volumes, ParticleSystemCustomData.Custom1);
            }
        }

        /// <summary>Bounds of the read particles (world); a point at the origin when none were read.</summary>
        public void Bounds(out Vector3 min, out Vector3 max)
        {
            min = Count > 0 ? _particles[0].position : Vector3.zero;
            max = min;
            for (int i = 1; i < Count; i++)
            {
                min = Vector3.Min(min, _particles[i].position);
                max = Vector3.Max(max, _particles[i].position);
            }
        }

        /// <summary>
        /// Colour of a thin piece of the liquid: its body colour lightened towards white by <paramref name="whiten"/>
        /// (a thin sheet or droplet absorbs little and catches the light), with opacity <paramref name="alpha"/>.
        /// </summary>
        public static Color ThinLiquidColor(LiquidPreset preset, float whiten, float alpha)
        {
            Color water = preset != null ? preset.WaterColor : new Color(0.08f, 0.42f, 0.48f, 1f);
            Color color = Color.Lerp(new Color(water.r, water.g, water.b, 1f), Color.white, whiten);
            color.a = alpha;
            return color;
        }
    }

    /// <summary>
    /// Spreads a particle rate over frames: accumulates rate × Δt and hands out whole particles, at least
    /// <c>minimum</c> and at most <c>maximum</c> per call. One per emitter, so emitters never share a budget.
    /// </summary>
    internal struct EmissionClock
    {
        private float _pending;

        /// <summary>Particles due this frame.</summary>
        public int Due(float perSecond, float deltaTime, int minimum, int maximum)
        {
            _pending += perSecond * deltaTime;
            int due = Mathf.Clamp((int)_pending, minimum, maximum);
            _pending = Mathf.Max(_pending - due, 0f);
            return due;
        }
    }
}
