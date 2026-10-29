using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace VspEngine
{
	/// <summary>
	/// Raw P/Invoke bindings of the native soft body solver (VspSoftBody_* in
	/// EngineHost). <see cref="SoftBody"/> is the managed facade meant to be used.
	///
	/// The simulation lives natively (<c>Physics/SoftBodySolver</c>): Verlet
	/// integration with XPBD distance constraints, a fixed and deterministic step,
	/// and no dependency on the scene, the renderer or the rigid-body world. A
	/// handle addresses one of those bodies; 0 means "no body", and a handle that
	/// was destroyed is refused by the native side (which logs the reason).
	/// </summary>
	internal static class SoftBodyApi
	{
		private const string LibraryName = "EngineHost";

		/// <summary>Index the native side returns for a refused particle or constraint.</summary>
		internal const uint InvalidIndex = 0xFFFFFFFFu;

		/// <summary>Floats one particle state occupies in a bulk copy (position, velocity, mass, pinned).</summary>
		internal const int ParticleStateFloatStride = 8;

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspSoftBody_Create();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspSoftBody_Destroy(uint softBodyHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspSoftBody_Clear(uint softBodyHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspSoftBody_AddParticle(
			uint softBodyHandle, float positionX, float positionY, float positionZ, float mass, int isPinned);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspSoftBody_AddConstraint(
			uint softBodyHandle, uint particleIndexA, uint particleIndexB, float compliance);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspSoftBody_BuildRope(
			uint softBodyHandle,
			float startX, float startY, float startZ,
			float endX, float endY, float endZ,
			uint segmentCount, float totalMass, float compliance);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspSoftBody_BuildCloth(
			uint softBodyHandle,
			float originX, float originY, float originZ,
			float width, float height,
			uint resolutionX, uint resolutionY, float totalMass, float compliance);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspSoftBody_PinParticle(uint softBodyHandle, uint particleIndex);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspSoftBody_IsParticlePinned(uint softBodyHandle, uint particleIndex);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspSoftBody_SetGravity(uint softBodyHandle, float gravityX, float gravityY, float gravityZ);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspSoftBody_GetGravity(uint softBodyHandle, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspSoftBody_SetDamping(uint softBodyHandle, float damping);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspSoftBody_GetDamping(uint softBodyHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspSoftBody_SetSubstepCount(uint softBodyHandle, uint substepCount);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspSoftBody_GetSubstepCount(uint softBodyHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspSoftBody_SetGroundPlaneHeight(uint softBodyHandle, float groundPlaneHeight);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspSoftBody_GetGroundPlaneHeight(uint softBodyHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspSoftBody_SetGroundFriction(uint softBodyHandle, float groundFriction);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspSoftBody_GetGroundFriction(uint softBodyHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspSoftBody_Step(uint softBodyHandle, float deltaSeconds);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspSoftBody_GetParticleCount(uint softBodyHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspSoftBody_GetConstraintCount(uint softBodyHandle);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspSoftBody_GetParticlePosition(uint softBodyHandle, uint particleIndex, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspSoftBody_GetParticleVelocity(uint softBodyHandle, uint particleIndex, [Out] float[] outXyz);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspSoftBody_GetParticleInverseMass(uint softBodyHandle, uint particleIndex);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspSoftBody_CopyParticlePositions(uint softBodyHandle, [Out] float[] outXyz, uint maxParticleCount);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspSoftBody_CopyParticleVelocities(uint softBodyHandle, [Out] float[] outXyz, uint maxParticleCount);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspSoftBody_CopyParticleStates(uint softBodyHandle, [Out] float[] outValues, uint maxParticleCount);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspSoftBody_GetConstraintLength(uint softBodyHandle, uint constraintIndex);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspSoftBody_CopyConstraintLengths(uint softBodyHandle, [Out] float[] outLengths, uint maxConstraintCount);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspSoftBody_GetConstraint(
			uint softBodyHandle,
			uint constraintIndex,
			[Out] uint[] outParticleIndexA,
			[Out] uint[] outParticleIndexB,
			[Out] float[] outRestLength,
			[Out] float[] outCompliance);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspSoftBody_GetMaximumStretchRatio(uint softBodyHandle);

		/// <summary>
		/// Runs the native self-test and writes its report into the buffer,
		/// returning the number of checks that FAILED (0 = everything passed) or -1
		/// when the buffer could not receive the report.
		/// </summary>
		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspSoftBody_RunSelfTest(byte[] bufferUtf8, int bufferCapacityBytes);
	}

	/// <summary>One point mass of a <see cref="SoftBody"/>, as a query reads it.</summary>
	public readonly struct SoftBodyParticle
	{
		/// <summary>Where the particle is, in the soft body's own space.</summary>
		public readonly Vector3 Position;

		/// <summary>Velocity, derived from the position change of the last step.</summary>
		public readonly Vector3 Velocity;

		/// <summary>1 / mass. Zero means infinitely heavy: a PINNED particle.</summary>
		public readonly float InverseMass;

		/// <summary>True while nothing may move the particle.</summary>
		public readonly bool IsPinned;

		internal SoftBodyParticle(Vector3 position, Vector3 velocity, float inverseMass, bool isPinned)
		{
			Position = position;
			Velocity = velocity;
			InverseMass = inverseMass;
			IsPinned = isPinned;
		}
	}

	/// <summary>
	/// Reference handle for a native soft body: a rope, a cloth patch, hair or a
	/// jelly - a set of point masses held together by distance constraints.
	///
	/// It is a STANDALONE simulation: it owns its particles and knows nothing
	/// about the scene, the collider world or the renderer. A script builds one,
	/// steps it with a fixed delta time, and reads the particles out to draw them
	/// (or to feed a mesh):
	///
	///     using SoftBody rope = SoftBody.CreateRope(
	///         new Vector3(0, 4, 0), new Vector3(0, 0, 0), 8, 1.0f, 0.0f);
	///     rope.GroundPlaneHeight = 0.0f;
	///     rope.Step(Time.DeltaTime);
	///     Vector3 free = rope.GetParticlePosition(rope.ParticleCount - 1);
	///
	/// The step is deterministic - no clock, no random numbers - so the same
	/// sequence of delta times always produces the same positions. Stepping does
	/// not allocate: the particles and constraints are allocated when the body is
	/// BUILT.
	///
	/// Particles are read one at a time (<see cref="GetParticlePosition"/>) or in
	/// bulk (<see cref="CopyParticles"/>, <see cref="CopyParticlePositions"/>),
	/// which is one interop call for the whole body rather than one per particle.
	/// </summary>
	public sealed class SoftBody : IDisposable
	{
		// Scratch buffers a query marshals through; kept per instance so a query
		// loop allocates nothing. Every output is its OWN buffer: the native side
		// writes each one through its own pointer, so two parameters sharing an
		// array would leave only the last value written.
		private readonly float[] xyzScratch = new float[3];
		private readonly uint[] endpointAScratch = new uint[1];
		private readonly uint[] endpointBScratch = new uint[1];
		private readonly float[] restLengthScratch = new float[1];
		private readonly float[] complianceScratch = new float[1];

		private uint nativeHandle;

		private SoftBody(uint handle)
		{
			nativeHandle = handle;
		}

		/// <summary>Native handle this object addresses (0 = invalid).</summary>
		public uint NativeHandle => nativeHandle;

		/// <summary>True while the native body is alive.</summary>
		public bool IsValid => nativeHandle != 0;

		// -----------------------------------------------------------------
		// Creation
		// -----------------------------------------------------------------

		/// <summary>An empty soft body, or null when the engine refused one.</summary>
		public static SoftBody? Create()
		{
			uint handle = SoftBodyApi.VspSoftBody_Create();
			return handle != 0 ? new SoftBody(handle) : null;
		}

		/// <summary>
		/// A straight rope of <paramref name="segmentCount"/> links running from
		/// <paramref name="start"/> to <paramref name="end"/>, pinned at its start
		/// and sharing <paramref name="totalMass"/> equally between its particles.
		/// A compliance of 0 makes it inextensible.
		/// </summary>
		public static SoftBody? CreateRope(
			Vector3 start, Vector3 end, int segmentCount, float totalMass, float compliance = 0.0f)
		{
			SoftBody? rope = Create();
			if (rope == null)
			{
				return null;
			}

			if (!rope.BuildRope(start, end, segmentCount, totalMass, compliance))
			{
				rope.Dispose();
				return null;
			}
			return rope;
		}

		/// <summary>
		/// A cloth patch of <paramref name="resolutionX"/> by
		/// <paramref name="resolutionY"/> cells in the X/Y plane, hanging from its
		/// top row at <paramref name="origin"/>, with <paramref name="totalMass"/>
		/// shared equally between its particles.
		/// </summary>
		public static SoftBody? CreateCloth(
			Vector3 origin, float width, float height, int resolutionX, int resolutionY,
			float totalMass, float compliance = 0.0f)
		{
			SoftBody? cloth = Create();
			if (cloth == null)
			{
				return null;
			}

			if (!cloth.BuildCloth(origin, width, height, resolutionX, resolutionY, totalMass, compliance))
			{
				cloth.Dispose();
				return null;
			}
			return cloth;
		}

		/// <summary>Releases the native body.</summary>
		public void Destroy()
		{
			if (nativeHandle != 0)
			{
				SoftBodyApi.VspSoftBody_Destroy(nativeHandle);
				nativeHandle = 0;
			}
		}

		public void Dispose() => Destroy();

		// -----------------------------------------------------------------
		// Building
		// -----------------------------------------------------------------

		/// <summary>Removes every particle and constraint (the reserved memory stays).</summary>
		public void Clear() => SoftBodyApi.VspSoftBody_Clear(nativeHandle);

		/// <summary>
		/// Adds one point mass and returns its index, or -1 when the body refused
		/// it (its particle limit, a mass that is not positive for an unpinned
		/// particle). A pinned particle may carry any mass: it never moves.
		/// </summary>
		public int AddParticle(Vector3 position, float mass, bool isPinned = false)
		{
			uint particleIndex = SoftBodyApi.VspSoftBody_AddParticle(
				nativeHandle, position.X, position.Y, position.Z, mass, isPinned ? 1 : 0);
			return particleIndex != SoftBodyApi.InvalidIndex ? (int)particleIndex : -1;
		}

		/// <summary>
		/// Adds a distance constraint between two particles and returns its index,
		/// or -1 when it was refused. The rest length is measured from where the
		/// two particles are NOW, which is what makes a body keep its shape.
		/// </summary>
		public int AddConstraint(int particleIndexA, int particleIndexB, float compliance = 0.0f)
		{
			uint constraintIndex = SoftBodyApi.VspSoftBody_AddConstraint(
				nativeHandle, (uint)particleIndexA, (uint)particleIndexB, compliance);
			return constraintIndex != SoftBodyApi.InvalidIndex ? (int)constraintIndex : -1;
		}

		/// <summary>Replaces the body with a rope (see <see cref="CreateRope"/>).</summary>
		public bool BuildRope(Vector3 start, Vector3 end, int segmentCount, float totalMass, float compliance = 0.0f) =>
			SoftBodyApi.VspSoftBody_BuildRope(
				nativeHandle,
				start.X, start.Y, start.Z, end.X, end.Y, end.Z,
				(uint)segmentCount, totalMass, compliance) != 0;

		/// <summary>Replaces the body with a cloth patch (see <see cref="CreateCloth"/>).</summary>
		public bool BuildCloth(
			Vector3 origin, float width, float height, int resolutionX, int resolutionY,
			float totalMass, float compliance = 0.0f) =>
			SoftBodyApi.VspSoftBody_BuildCloth(
				nativeHandle,
				origin.X, origin.Y, origin.Z, width, height,
				(uint)resolutionX, (uint)resolutionY, totalMass, compliance) != 0;

		/// <summary>Pins a particle so nothing can move it.</summary>
		public bool PinParticle(int particleIndex) =>
			SoftBodyApi.VspSoftBody_PinParticle(nativeHandle, (uint)particleIndex) != 0;

		/// <summary>True while the particle is an anchor.</summary>
		public bool IsParticlePinned(int particleIndex) =>
			SoftBodyApi.VspSoftBody_IsParticlePinned(nativeHandle, (uint)particleIndex) != 0;

		// -----------------------------------------------------------------
		// Settings
		// -----------------------------------------------------------------

		/// <summary>Acceleration applied to every unpinned particle each step.</summary>
		public Vector3 Gravity
		{
			get
			{
				SoftBodyApi.VspSoftBody_GetGravity(nativeHandle, xyzScratch);
				return new Vector3(xyzScratch[0], xyzScratch[1], xyzScratch[2]);
			}
			set => SoftBodyApi.VspSoftBody_SetGravity(nativeHandle, value.X, value.Y, value.Z);
		}

		/// <summary>Velocity damping per second: 0 keeps the body's energy, larger values bleed it away.</summary>
		public float Damping
		{
			get => SoftBodyApi.VspSoftBody_GetDamping(nativeHandle);
			set => SoftBodyApi.VspSoftBody_SetDamping(nativeHandle, value);
		}

		/// <summary>XPBD projection passes one step runs over the constraints (1..64).</summary>
		public int SubstepCount
		{
			get => (int)SoftBodyApi.VspSoftBody_GetSubstepCount(nativeHandle);
			set => SoftBodyApi.VspSoftBody_SetSubstepCount(nativeHandle, (uint)value);
		}

		/// <summary>
		/// Height of the ground plane the particles are clamped against. The
		/// default is far below anything a scene places, which means "no plane".
		/// </summary>
		public float GroundPlaneHeight
		{
			get => SoftBodyApi.VspSoftBody_GetGroundPlaneHeight(nativeHandle);
			set => SoftBodyApi.VspSoftBody_SetGroundPlaneHeight(nativeHandle, value);
		}

		/// <summary>Fraction of the tangential velocity a particle loses when it touches the ground (0..1).</summary>
		public float GroundFriction
		{
			get => SoftBodyApi.VspSoftBody_GetGroundFriction(nativeHandle);
			set => SoftBodyApi.VspSoftBody_SetGroundFriction(nativeHandle, value);
		}

		// -----------------------------------------------------------------
		// Simulation
		// -----------------------------------------------------------------

		/// <summary>
		/// Advances the body by one fixed step. A delta time that is not positive
		/// is refused by the native side (which logs why) and changes nothing.
		/// </summary>
		public void Step(float deltaSeconds) => SoftBodyApi.VspSoftBody_Step(nativeHandle, deltaSeconds);

		// -----------------------------------------------------------------
		// Queries
		// -----------------------------------------------------------------

		/// <summary>Particles the body holds.</summary>
		public int ParticleCount => (int)SoftBodyApi.VspSoftBody_GetParticleCount(nativeHandle);

		/// <summary>Distance constraints the body holds.</summary>
		public int ConstraintCount => (int)SoftBodyApi.VspSoftBody_GetConstraintCount(nativeHandle);

		/// <summary>Where a particle is (the origin for an index the body does not have).</summary>
		public Vector3 GetParticlePosition(int particleIndex)
		{
			if (SoftBodyApi.VspSoftBody_GetParticlePosition(nativeHandle, (uint)particleIndex, xyzScratch) == 0)
			{
				return Vector3.Zero;
			}
			return new Vector3(xyzScratch[0], xyzScratch[1], xyzScratch[2]);
		}

		/// <summary>How fast a particle moves (zero for an index the body does not have).</summary>
		public Vector3 GetParticleVelocity(int particleIndex)
		{
			if (SoftBodyApi.VspSoftBody_GetParticleVelocity(nativeHandle, (uint)particleIndex, xyzScratch) == 0)
			{
				return Vector3.Zero;
			}
			return new Vector3(xyzScratch[0], xyzScratch[1], xyzScratch[2]);
		}

		/// <summary>1 / mass of a particle: 0 means it is pinned.</summary>
		public float GetParticleInverseMass(int particleIndex) =>
			SoftBodyApi.VspSoftBody_GetParticleInverseMass(nativeHandle, (uint)particleIndex);

		/// <summary>Copies the whole particle array into one span-backed call, returning how many were written.</summary>
		public int CopyParticlePositions(Vector3[] destination)
		{
			if (destination == null)
			{
				throw new ArgumentNullException(nameof(destination));
			}
			if (destination.Length == 0 || !IsValid)
			{
				return 0;
			}

			float[] positionsXyz = new float[destination.Length * 3];
			uint copyCount = SoftBodyApi.VspSoftBody_CopyParticlePositions(nativeHandle, positionsXyz, (uint)destination.Length);
			for (int particleIndex = 0; particleIndex < copyCount; ++particleIndex)
			{
				destination[particleIndex] = new Vector3(
					positionsXyz[(particleIndex * 3) + 0],
					positionsXyz[(particleIndex * 3) + 1],
					positionsXyz[(particleIndex * 3) + 2]);
			}
			return (int)copyCount;
		}

		/// <summary>Copies every particle velocity, returning how many were written.</summary>
		public int CopyParticleVelocities(Vector3[] destination)
		{
			if (destination == null)
			{
				throw new ArgumentNullException(nameof(destination));
			}
			if (destination.Length == 0 || !IsValid)
			{
				return 0;
			}

			float[] velocitiesXyz = new float[destination.Length * 3];
			uint copyCount = SoftBodyApi.VspSoftBody_CopyParticleVelocities(nativeHandle, velocitiesXyz, (uint)destination.Length);
			for (int particleIndex = 0; particleIndex < copyCount; ++particleIndex)
			{
				destination[particleIndex] = new Vector3(
					velocitiesXyz[(particleIndex * 3) + 0],
					velocitiesXyz[(particleIndex * 3) + 1],
					velocitiesXyz[(particleIndex * 3) + 2]);
			}
			return (int)copyCount;
		}

		/// <summary>Copies every particle state - position, velocity, mass and pin - in one call.</summary>
		public int CopyParticles(SoftBodyParticle[] destination)
		{
			if (destination == null)
			{
				throw new ArgumentNullException(nameof(destination));
			}
			if (destination.Length == 0 || !IsValid)
			{
				return 0;
			}

			float[] states = new float[destination.Length * SoftBodyApi.ParticleStateFloatStride];
			uint copyCount = SoftBodyApi.VspSoftBody_CopyParticleStates(nativeHandle, states, (uint)destination.Length);
			for (int particleIndex = 0; particleIndex < copyCount; ++particleIndex)
			{
				int stateOffset = particleIndex * SoftBodyApi.ParticleStateFloatStride;
				destination[particleIndex] = new SoftBodyParticle(
					new Vector3(states[stateOffset + 0], states[stateOffset + 1], states[stateOffset + 2]),
					new Vector3(states[stateOffset + 3], states[stateOffset + 4], states[stateOffset + 5]),
					states[stateOffset + 6],
					states[stateOffset + 7] != 0.0f);
			}
			return (int)copyCount;
		}

		/// <summary>Every particle of the body, in one bulk copy.</summary>
		public SoftBodyParticle[] GetParticles()
		{
			SoftBodyParticle[] particles = new SoftBodyParticle[ParticleCount];
			CopyParticles(particles);
			return particles;
		}

		/// <summary>Current length of a constraint (0 for an index the body does not have).</summary>
		public float GetConstraintLength(int constraintIndex) =>
			SoftBodyApi.VspSoftBody_GetConstraintLength(nativeHandle, (uint)constraintIndex);

		/// <summary>Copies every constraint length, returning how many were written.</summary>
		public int CopyConstraintLengths(float[] destination)
		{
			if (destination == null)
			{
				throw new ArgumentNullException(nameof(destination));
			}
			if (destination.Length == 0 || !IsValid)
			{
				return 0;
			}
			return (int)SoftBodyApi.VspSoftBody_CopyConstraintLengths(nativeHandle, destination, (uint)destination.Length);
		}

		/// <summary>
		/// The two particles a constraint holds together, its rest length and its
		/// compliance. False for an index the body does not have.
		/// </summary>
		public bool TryGetConstraint(
			int constraintIndex,
			out int particleIndexA,
			out int particleIndexB,
			out float restLength,
			out float compliance)
		{
			particleIndexA = -1;
			particleIndexB = -1;
			restLength = 0.0f;
			compliance = 0.0f;

			if (SoftBodyApi.VspSoftBody_GetConstraint(
				nativeHandle, (uint)constraintIndex, endpointAScratch, endpointBScratch, restLengthScratch, complianceScratch) == 0)
			{
				return false;
			}

			particleIndexA = (int)endpointAScratch[0];
			particleIndexB = (int)endpointBScratch[0];
			restLength = restLengthScratch[0];
			compliance = complianceScratch[0];
			return true;
		}

		/// <summary>
		/// Longest current length divided by the rest length of the same
		/// constraint: 1 is exactly as long as it was built, 1.5 is stretched by
		/// half. The diagnostic that says whether the solver is stiff enough.
		/// </summary>
		public float MaximumStretchRatio => SoftBodyApi.VspSoftBody_GetMaximumStretchRatio(nativeHandle);

		// -----------------------------------------------------------------
		// Self-test
		// -----------------------------------------------------------------

		// The native report is a few hundred bytes of text; one page is room to
		// spare, and a longer one is truncated by the native side rather than
		// overflowing it.
		private const int ReportBufferByteCount = 4096;

		/// <summary>
		/// Runs the module's native self-test - a hanging rope, a cloth patch and a
		/// particle system, all stepped deterministically - and returns its report:
		/// one PASS/FAIL line per check, followed by a summary line. The demo logs
		/// it once at startup.
		/// </summary>
		public static string RunSelfTest()
		{
			RunSelfTest(out string reportText);
			return reportText;
		}

		/// <summary>
		/// The same self-test, reporting how many checks FAILED (0 = everything
		/// passed). A negative result means the report could not be produced, which
		/// the native side has already logged.
		/// </summary>
		public static int RunSelfTest(out string reportText)
		{
			byte[] reportBuffer = new byte[ReportBufferByteCount];
			int failedCheckCount = SoftBodyApi.VspSoftBody_RunSelfTest(reportBuffer, reportBuffer.Length);

			if (failedCheckCount < 0)
			{
				reportText = string.Empty;
				return failedCheckCount;
			}

			// The native side always terminates the text, so the first zero byte is
			// the end of the report.
			int byteCount = Array.IndexOf(reportBuffer, (byte)0);
			if (byteCount < 0)
			{
				byteCount = reportBuffer.Length;
			}

			reportText = Encoding.UTF8.GetString(reportBuffer, 0, byteCount);
			return failedCheckCount;
		}
	}
}
