using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// Raw P/Invoke bindings of the native particle system (VspParticleSystem_*
	/// in EngineHost). <see cref="Particles"/> is the managed facade meant to be used.
	///
	/// The simulation lives natively (<c>Physics/ParticleSystem</c>): a fixed pool
	/// of particles stepped with semi-implicit Euler, fed by an emitter whose
	/// randomness is the engine's own seeded generator (never rand()), so a seeded
	/// system replays exactly. A handle addresses one of those systems; 0 means
	/// "no system", and a handle that was destroyed is refused by the native side
	/// (which logs the reason).
	/// </summary>
	internal static class ParticleSystemApi
	{
		private const string LibraryName = "EngineHost";

		/// <summary>
		/// Floats one particle occupies in a bulk copy:
		/// position (3), velocity (3), colour (4), size, age, lifetime.
		/// </summary>
		internal const int ParticleFloatStride = 13;

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspParticleSystem_Create();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspParticleSystem_Destroy(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetCapacity(uint particleSystemHandle, uint capacity);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspParticleSystem_GetCapacity(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetEmissionRate(uint particleSystemHandle, float emissionRate);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspParticleSystem_GetEmissionRate(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetEmitterPosition(uint particleSystemHandle, float positionX, float positionY, float positionZ);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspParticleSystem_GetEmitterPosition(uint particleSystemHandle, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetEmitterShape(uint particleSystemHandle, int emitterShape);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspParticleSystem_GetEmitterShape(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetEmitterRadius(uint particleSystemHandle, float emitterRadius);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspParticleSystem_GetEmitterRadius(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetEmitterExtents(uint particleSystemHandle, float extentX, float extentY, float extentZ);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspParticleSystem_GetEmitterExtents(uint particleSystemHandle, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetInitialSpeedRange(uint particleSystemHandle, float minimumSpeed, float maximumSpeed);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspParticleSystem_GetMinimumInitialSpeed(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspParticleSystem_GetMaximumInitialSpeed(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetGravity(uint particleSystemHandle, float gravityX, float gravityY, float gravityZ);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspParticleSystem_GetGravity(uint particleSystemHandle, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetDrag(uint particleSystemHandle, float drag);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspParticleSystem_GetDrag(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetStartColor(uint particleSystemHandle, float red, float green, float blue, float alpha);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspParticleSystem_GetStartColor(uint particleSystemHandle, [Out] float[] outRgba);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetEndColor(uint particleSystemHandle, float red, float green, float blue, float alpha);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspParticleSystem_GetEndColor(uint particleSystemHandle, [Out] float[] outRgba);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetStartSize(uint particleSystemHandle, float startSize);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspParticleSystem_GetStartSize(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetEndSize(uint particleSystemHandle, float endSize);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspParticleSystem_GetEndSize(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetLifetimeRange(uint particleSystemHandle, float minimumSeconds, float maximumSeconds);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspParticleSystem_GetMinimumLifetime(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspParticleSystem_GetMaximumLifetime(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_SetSeed(uint particleSystemHandle, uint seed);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspParticleSystem_GetSeed(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_Reset(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspParticleSystem_Step(uint particleSystemHandle, float deltaSeconds);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspParticleSystem_GetAliveCount(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspParticleSystem_GetEmittedCount(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspParticleSystem_GetDroppedCount(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspParticleSystem_GetElapsedSeconds(uint particleSystemHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspParticleSystem_GetParticle(uint particleSystemHandle, uint particleIndex, [Out] float[] outValues);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspParticleSystem_CopyParticles(uint particleSystemHandle, [Out] float[] outValues, uint maxParticleCount);
	}

	/// <summary>Where the particles of an emitter are born.</summary>
	public enum ParticleEmitterShape
	{
		/// <summary>All of them at the emitter's own position.</summary>
		Point = 0,

		/// <summary>Uniformly inside a ball of <c>EmitterRadius</c> around it.</summary>
		Sphere = 1,

		/// <summary>Uniformly inside a box of <c>EmitterExtents</c> around it.</summary>
		Box = 2,
	}

	/// <summary>
	/// One particle as a query reads it. Colour and size are what the particle
	/// looks like RIGHT NOW: the system interpolates them between its start and end
	/// values as the particle ages.
	/// </summary>
	public readonly struct Particle
	{
		public readonly Vector3 Position;
		public readonly Vector3 Velocity;
		public readonly Vector4 Color;
		public readonly float Size;
		public readonly float Age;
		public readonly float Lifetime;

		internal Particle(Vector3 position, Vector3 velocity, Vector4 color, float size, float age, float lifetime)
		{
			Position = position;
			Velocity = velocity;
			Color = color;
			Size = size;
			Age = age;
			Lifetime = lifetime;
		}

		/// <summary>How much of its life the particle has used, in [0, 1].</summary>
		public float AgeFraction => Lifetime > 0.0f ? Math.Min(Age / Lifetime, 1.0f) : 1.0f;
	}

	/// <summary>
	/// Reference handle for a native particle system: a fixed pool of particles, an
	/// emitter that fills it, and one step that moves and ages what is alive.
	///
	/// It is a STANDALONE simulation: it owns its particles and knows nothing about
	/// the scene, the renderer or the collider world. A script configures one and
	/// steps it, then reads the live particles out to draw them:
	///
	///     using Particles sparks = Particles.Create();
	///     sparks.EmissionRate = 120.0f;
	///     sparks.EmitterShape = ParticleEmitterShape.Sphere;
	///     sparks.EmitterRadius = 0.4f;
	///     sparks.SetLifetimeRange(0.6f, 1.2f);
	///     sparks.SetInitialSpeedRange(1.5f, 3.0f);
	///     sparks.StartColor = new Vector4(1.0f, 0.8f, 0.3f, 1.0f);
	///     sparks.EndColor = new Vector4(0.8f, 0.2f, 0.1f, 0.0f);
	///     sparks.Step(Time.DeltaTime);
	///     Particle[] live = sparks.GetAliveParticles();
	///
	/// The pool is the cap: <see cref="Capacity"/> decides how many particles may
	/// live at once, and an emission the cap refuses is counted in
	/// <see cref="DroppedCount"/> (and reported once in the engine log) instead of
	/// disappearing silently.
	///
	/// The randomness is the engine's own seeded generator: the same
	/// <see cref="Seed"/>, settings and delta times produce exactly the same
	/// particles on every machine, and <see cref="Reset"/> puts the generator back
	/// to the seed so a run can be replayed.
	/// </summary>
	public sealed class Particles : IDisposable
	{
		// Scratch buffers a query marshals through; kept per instance so a query
		// loop allocates nothing.
		private readonly float[] xyzScratch = new float[3];
		private readonly float[] rgbaScratch = new float[4];
		private readonly float[] particleScratch = new float[ParticleSystemApi.ParticleFloatStride];

		private uint nativeHandle;

		private Particles(uint handle)
		{
			nativeHandle = handle;
		}

		/// <summary>Native handle this object addresses (0 = invalid).</summary>
		public uint NativeHandle => nativeHandle;

		/// <summary>True while the native system is alive.</summary>
		public bool IsValid => nativeHandle != 0;

		/// <summary>A particle system with the engine's default pool, or null when it was refused.</summary>
		public static Particles? Create()
		{
			uint handle = ParticleSystemApi.VspParticleSystem_Create();
			return handle != 0 ? new Particles(handle) : null;
		}

		/// <summary>Releases the native system.</summary>
		public void Destroy()
		{
			if (nativeHandle != 0)
			{
				ParticleSystemApi.VspParticleSystem_Destroy(nativeHandle);
				nativeHandle = 0;
			}
		}

		public void Dispose() => Destroy();

		// -----------------------------------------------------------------
		// Pool
		// -----------------------------------------------------------------

		/// <summary>
		/// How many particles may live at once. Growing the pool keeps the live
		/// ones; shrinking it drops the particles that no longer fit, which the
		/// native side reports.
		/// </summary>
		public int Capacity
		{
			get => (int)ParticleSystemApi.VspParticleSystem_GetCapacity(nativeHandle);
			set => ParticleSystemApi.VspParticleSystem_SetCapacity(nativeHandle, (uint)value);
		}

		// -----------------------------------------------------------------
		// Emitter
		// -----------------------------------------------------------------

		/// <summary>Particles born per second (0 emits nothing).</summary>
		public float EmissionRate
		{
			get => ParticleSystemApi.VspParticleSystem_GetEmissionRate(nativeHandle);
			set => ParticleSystemApi.VspParticleSystem_SetEmissionRate(nativeHandle, value);
		}

		/// <summary>Where the particles are born, in the system's own space.</summary>
		public Vector3 EmitterPosition
		{
			get
			{
				ParticleSystemApi.VspParticleSystem_GetEmitterPosition(nativeHandle, xyzScratch);
				return new Vector3(xyzScratch[0], xyzScratch[1], xyzScratch[2]);
			}
			set => ParticleSystemApi.VspParticleSystem_SetEmitterPosition(nativeHandle, value.X, value.Y, value.Z);
		}

		/// <summary>Point, ball or box around the emitter's position.</summary>
		public ParticleEmitterShape EmitterShape
		{
			get => (ParticleEmitterShape)ParticleSystemApi.VspParticleSystem_GetEmitterShape(nativeHandle);
			set => ParticleSystemApi.VspParticleSystem_SetEmitterShape(nativeHandle, (int)value);
		}

		/// <summary>Radius of a Sphere emitter.</summary>
		public float EmitterRadius
		{
			get => ParticleSystemApi.VspParticleSystem_GetEmitterRadius(nativeHandle);
			set => ParticleSystemApi.VspParticleSystem_SetEmitterRadius(nativeHandle, value);
		}

		/// <summary>HALF extents of a Box emitter.</summary>
		public Vector3 EmitterExtents
		{
			get
			{
				ParticleSystemApi.VspParticleSystem_GetEmitterExtents(nativeHandle, xyzScratch);
				return new Vector3(xyzScratch[0], xyzScratch[1], xyzScratch[2]);
			}
			set => ParticleSystemApi.VspParticleSystem_SetEmitterExtents(nativeHandle, value.X, value.Y, value.Z);
		}

		/// <summary>Speed the particles are born with, in units per second.</summary>
		public void SetInitialSpeedRange(float minimumSpeed, float maximumSpeed) =>
			ParticleSystemApi.VspParticleSystem_SetInitialSpeedRange(nativeHandle, minimumSpeed, maximumSpeed);

		public float MinimumInitialSpeed => ParticleSystemApi.VspParticleSystem_GetMinimumInitialSpeed(nativeHandle);

		public float MaximumInitialSpeed => ParticleSystemApi.VspParticleSystem_GetMaximumInitialSpeed(nativeHandle);

		/// <summary>How long the particles live, in seconds.</summary>
		public void SetLifetimeRange(float minimumSeconds, float maximumSeconds) =>
			ParticleSystemApi.VspParticleSystem_SetLifetimeRange(nativeHandle, minimumSeconds, maximumSeconds);

		public float MinimumLifetime => ParticleSystemApi.VspParticleSystem_GetMinimumLifetime(nativeHandle);

		public float MaximumLifetime => ParticleSystemApi.VspParticleSystem_GetMaximumLifetime(nativeHandle);

		// -----------------------------------------------------------------
		// Motion and look
		// -----------------------------------------------------------------

		/// <summary>Acceleration applied to every live particle each step.</summary>
		public Vector3 Gravity
		{
			get
			{
				ParticleSystemApi.VspParticleSystem_GetGravity(nativeHandle, xyzScratch);
				return new Vector3(xyzScratch[0], xyzScratch[1], xyzScratch[2]);
			}
			set => ParticleSystemApi.VspParticleSystem_SetGravity(nativeHandle, value.X, value.Y, value.Z);
		}

		/// <summary>How strongly the particles are slowed down, per second (0 keeps their speed).</summary>
		public float Drag
		{
			get => ParticleSystemApi.VspParticleSystem_GetDrag(nativeHandle);
			set => ParticleSystemApi.VspParticleSystem_SetDrag(nativeHandle, value);
		}

		/// <summary>Colour a particle is born with (and ages away from).</summary>
		public Vector4 StartColor
		{
			get
			{
				ParticleSystemApi.VspParticleSystem_GetStartColor(nativeHandle, rgbaScratch);
				return new Vector4(rgbaScratch[0], rgbaScratch[1], rgbaScratch[2], rgbaScratch[3]);
			}
			set => ParticleSystemApi.VspParticleSystem_SetStartColor(nativeHandle, value.X, value.Y, value.Z, value.W);
		}

		/// <summary>Colour a particle has at the end of its lifetime.</summary>
		public Vector4 EndColor
		{
			get
			{
				ParticleSystemApi.VspParticleSystem_GetEndColor(nativeHandle, rgbaScratch);
				return new Vector4(rgbaScratch[0], rgbaScratch[1], rgbaScratch[2], rgbaScratch[3]);
			}
			set => ParticleSystemApi.VspParticleSystem_SetEndColor(nativeHandle, value.X, value.Y, value.Z, value.W);
		}

		/// <summary>Size a particle is born with.</summary>
		public float StartSize
		{
			get => ParticleSystemApi.VspParticleSystem_GetStartSize(nativeHandle);
			set => ParticleSystemApi.VspParticleSystem_SetStartSize(nativeHandle, value);
		}

		/// <summary>Size a particle has at the end of its lifetime.</summary>
		public float EndSize
		{
			get => ParticleSystemApi.VspParticleSystem_GetEndSize(nativeHandle);
			set => ParticleSystemApi.VspParticleSystem_SetEndSize(nativeHandle, value);
		}

		// -----------------------------------------------------------------
		// Determinism
		// -----------------------------------------------------------------

		/// <summary>
		/// Seed of the generator the emitter draws from. Setting it restarts the
		/// sequence, so the same seed produces the same particles.
		/// </summary>
		public uint Seed
		{
			get => ParticleSystemApi.VspParticleSystem_GetSeed(nativeHandle);
			set => ParticleSystemApi.VspParticleSystem_SetSeed(nativeHandle, value);
		}

		/// <summary>
		/// Empties the pool and puts the counters, the elapsed time and the
		/// generator back: a system that is reset and stepped again replays exactly
		/// what it produced before.
		/// </summary>
		public void Reset() => ParticleSystemApi.VspParticleSystem_Reset(nativeHandle);

		// -----------------------------------------------------------------
		// Simulation
		// -----------------------------------------------------------------

		/// <summary>
		/// Advances the system by one step. A delta time that is not positive is
		/// refused by the native side (which logs why) and changes nothing.
		/// </summary>
		public void Step(float deltaSeconds) => ParticleSystemApi.VspParticleSystem_Step(nativeHandle, deltaSeconds);

		// -----------------------------------------------------------------
		// Queries
		// -----------------------------------------------------------------

		/// <summary>Live particles, which are the ones indices 0..AliveCount-1 address.</summary>
		public int AliveCount => (int)ParticleSystemApi.VspParticleSystem_GetAliveCount(nativeHandle);

		/// <summary>Particles emitted since the system was created or reset.</summary>
		public int EmittedCount => (int)ParticleSystemApi.VspParticleSystem_GetEmittedCount(nativeHandle);

		/// <summary>Emissions the capacity refused - the system's own report of what it could not do.</summary>
		public int DroppedCount => (int)ParticleSystemApi.VspParticleSystem_GetDroppedCount(nativeHandle);

		/// <summary>Seconds the system has been stepped for.</summary>
		public float ElapsedSeconds => ParticleSystemApi.VspParticleSystem_GetElapsedSeconds(nativeHandle);

		/// <summary>The i-th live particle. False for an index outside the live range.</summary>
		public bool TryGetParticle(int particleIndex, out Particle particle)
		{
			particle = default;
			if (ParticleSystemApi.VspParticleSystem_GetParticle(nativeHandle, (uint)particleIndex, particleScratch) == 0)
			{
				return false;
			}

			particle = ReadParticle(particleScratch, 0);
			return true;
		}

		/// <summary>Copies the live particles into one span-backed call, returning how many were written.</summary>
		public int CopyAliveParticles(Particle[] destination)
		{
			if (destination == null)
			{
				throw new ArgumentNullException(nameof(destination));
			}
			if (destination.Length == 0 || !IsValid)
			{
				return 0;
			}

			float[] values = new float[destination.Length * ParticleSystemApi.ParticleFloatStride];
			uint copyCount = ParticleSystemApi.VspParticleSystem_CopyParticles(nativeHandle, values, (uint)destination.Length);
			for (int particleIndex = 0; particleIndex < copyCount; ++particleIndex)
			{
				destination[particleIndex] = ReadParticle(values, particleIndex * ParticleSystemApi.ParticleFloatStride);
			}
			return (int)copyCount;
		}

		/// <summary>Every live particle, in one bulk copy.</summary>
		public Particle[] GetAliveParticles()
		{
			Particle[] particles = new Particle[AliveCount];
			CopyAliveParticles(particles);
			return particles;
		}

		/// <summary>Reads one particle out of a flat float block of the native stride.</summary>
		private static Particle ReadParticle(float[] values, int offset) =>
			new Particle(
				new Vector3(values[offset + 0], values[offset + 1], values[offset + 2]),
				new Vector3(values[offset + 3], values[offset + 4], values[offset + 5]),
				new Vector4(values[offset + 6], values[offset + 7], values[offset + 8], values[offset + 9]),
				values[offset + 10],
				values[offset + 11],
				values[offset + 12]);
	}
}
