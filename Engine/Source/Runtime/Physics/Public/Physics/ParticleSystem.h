#pragma once

#include "Core/Core.h"
#include "Core/Templates/ArrayList.h"
#include "Core/Math/Vector3.h"
#include "Core/Math/Vector4.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// ParticleEmitterShape
	// -------------------------------------------------------------------------
	// Where the particles of an emitter are born: at its position (Point), in the
	// ball around it (Sphere) or in the box around it (Box). The size of the ball
	// is its radius, the size of the box its half extents.
	// -------------------------------------------------------------------------
	enum class ParticleEmitterShape : uint32
	{
		Point = 0,
		Sphere = 1,
		Box = 2,
	};

	// -------------------------------------------------------------------------
	// Particle
	// -------------------------------------------------------------------------
	// One particle of a CPU particle system. Unlike a soft body's point mass it
	// has no mass, no neighbours and no constraints: it is a position, a
	// velocity, how it looks and how long it has left to live.
	//
	// Colour and size are interpolated between the system's start and end values
	// as the particle ages, so a system that fades out or shrinks only has to say
	// so once.
	// -------------------------------------------------------------------------
	struct Particle
	{
		// Where the particle is, in the system's own space.
		Vector3 Position = Vector3::Zero;

		// How fast it moves, in units per second.
		Vector3 Velocity = Vector3::Zero;

		// Colour of the particle right now (interpolated from start to end).
		Vector4 Color = Vector4::One;

		// Size of the particle right now (interpolated from start to end).
		float fSize = 1.0f;

		// How long the particle has lived, in seconds.
		float fAgeSeconds = 0.0f;

		// How long it may live, in seconds. The particle dies when the age
		// reaches it.
		float fLifetimeSeconds = 1.0f;

		// True while the particle is part of the live range of its system.
		bool bIsAlive = false;
	};

	// -------------------------------------------------------------------------
	// ParticleSystem
	// -------------------------------------------------------------------------
	// A CPU particle system: a FIXED pool of particles, an emitter that fills it,
	// and one semi-implicit Euler step that moves and ages what is alive.
	//
	// A step, in order:
	//
	//   integrate  velocity += gravity * dt, then velocity /= (1 + drag * dt),
	//              then position += velocity * dt (the SEMI-IMPLICIT order: the
	//              position moves with the velocity that was just updated)
	//   age        every live particle grows older, and its colour and size follow
	//              the age between the start and the end values
	//   retire     a particle whose age reached its lifetime gives its slot back
	//   emit       floor(rate * elapsed) particles are born at the emitter, in the
	//              shape it was given, with a random direction and a speed and
	//              lifetime inside their ranges
	//
	// The pool is fixed: SetCapacity decides how many particles may live at once,
	// a particle is never allocated during a step, and an emission the cap cannot
	// take is COUNTED in GetDroppedCount() and reported once through the log - an
	// emitter that silently drops is an emitter whose rate is a lie.
	//
	// DETERMINISM. The randomness is the engine's own 32-bit LCG seeded through
	// SetSeed, never rand(): the same seed, the same settings and the same delta
	// times produce exactly the same particles. Reset() puts the seed back, so a
	// system can be replayed.
	//
	// Every failure is reported through a return value and logged inside the
	// function that detected it; nothing throws.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList member: header-only template.
	class RUNTIME_API ParticleSystem
	{
	public:
		// Most particles one system may hold. A larger capacity is refused rather
		// than allocated.
		static constexpr uint32 k_nMaxCapacity = 65536;
		static constexpr uint32 k_nDefaultCapacity = 1024;

		// Most particles one STEP may emit before the rate itself is refused: the
		// count has to fit a 32-bit integer, and an emitter wanting more than this
		// in one step is a mistake rather than a burst.
		static constexpr uint32 k_nMaxEmissionPerStep = 1048576u;

		// Floats CopyAliveParticles writes per particle:
		//   [0..2] position, [3..5] velocity, [6..9] colour (RGBA),
		//   [10] size, [11] age, [12] lifetime
		static constexpr uint32 k_nParticleFloatStride = 13;

		// Gravity the system starts with: Earth's, down the engine's -Y.
		static constexpr float k_fEarthGravity = -9.81f;

		// Seed the system starts with, and the seed Reset() puts back.
		static constexpr uint32 k_nDefaultSeed = 1u;

		// The pool starts at the default capacity, emits nothing and holds no
		// particle: a system does nothing until it is configured.
		ParticleSystem();

		// -------- Pool --------

		// How many particles may live at once. Growing the pool keeps the live ones;
		// SHRINKING it drops the particles that no longer fit, which is reported.
		// 0 or more than k_nMaxCapacity is refused (and logged).
		void SetCapacity(uint32 uCapacity);
		uint32 GetCapacity() const { return m_uCapacity; }

		// -------- Emitter --------

		// Particles born per second. 0 (the default) emits nothing. A negative or
		// non-finite rate is refused (and logged).
		void SetEmissionRate(float fEmissionRate);
		float GetEmissionRate() const { return m_fEmissionRate; }

		void SetEmitterPosition(const Vector3& EmitterPosition);
		const Vector3& GetEmitterPosition() const { return m_EmitterPosition; }

		void SetEmitterShape(ParticleEmitterShape eEmitterShape);
		ParticleEmitterShape GetEmitterShape() const { return m_eEmitterShape; }

		// Radius of a Sphere emitter, in world units. Must not be negative.
		void SetEmitterRadius(float fEmitterRadius);
		float GetEmitterRadius() const { return m_fEmitterRadius; }

		// HALF extents of a Box emitter, in world units. Must not be negative.
		void SetEmitterExtents(const Vector3& EmitterExtents);
		const Vector3& GetEmitterExtents() const { return m_EmitterExtents; }

		// Speed the particles are born with, in units per second. The two values
		// must be finite and the minimum must not exceed the maximum.
		void SetInitialSpeedRange(float fMinimumSpeed, float fMaximumSpeed);
		float GetMinimumInitialSpeed() const { return m_fMinimumInitialSpeed; }
		float GetMaximumInitialSpeed() const { return m_fMaximumInitialSpeed; }

		// Lifetime the particles are born with, in seconds. Both values must be
		// finite, the minimum must not be negative and must not exceed the maximum.
		void SetLifetimeRange(float fMinimumSeconds, float fMaximumSeconds);
		float GetMinimumLifetime() const { return m_fMinimumLifetimeSeconds; }
		float GetMaximumLifetime() const { return m_fMaximumLifetimeSeconds; }

		// -------- Motion and look --------

		void SetGravity(const Vector3& Gravity);
		const Vector3& GetGravity() const { return m_Gravity; }

		// How strongly the particles are slowed down, per second. 0 keeps their
		// speed; larger values bleed it away. A negative value is refused.
		void SetDrag(float fDrag);
		float GetDrag() const { return m_fDrag; }

		void SetStartColor(const Vector4& StartColor);
		const Vector4& GetStartColor() const { return m_StartColor; }

		void SetEndColor(const Vector4& EndColor);
		const Vector4& GetEndColor() const { return m_EndColor; }

		// Size at birth and at the end of the lifetime. Both must not be negative.
		void SetStartSize(float fStartSize);
		float GetStartSize() const { return m_fStartSize; }

		void SetEndSize(float fEndSize);
		float GetEndSize() const { return m_fEndSize; }

		// -------- Determinism --------

		// Sets the seed of the generator the emitter draws from. The state is put
		// back to the seed as well, so setting the same seed twice restarts the
		// same sequence.
		void SetSeed(uint32 uSeed);
		uint32 GetSeed() const { return m_uSeed; }

		// Empties the pool and puts the counters, the elapsed time and the
		// generator back to where they were: a system that is Reset and stepped
		// with the same delta times replays exactly what it produced before.
		void Reset();

		// -------- Simulation --------

		// Advances the system by one step. The caller decides the step (usually the
		// engine's frame delta), and a delta time that is not positive is refused
		// (and logged).
		void Step(float fDeltaSeconds);

		// -------- Queries --------

		// Live particles. They are kept COMPACT at the front of the pool, so the
		// i-th live particle is the one at index i and a renderer can copy the
		// whole live range in one call.
		uint32 GetAliveCount() const { return m_uAliveCount; }

		// Particles the system has emitted since it was created or reset.
		uint32 GetEmittedCount() const { return m_uEmittedCount; }

		// Emissions the capacity refused: the system's own report of what it could
		// not do.
		uint32 GetDroppedCount() const { return m_uDroppedCount; }

		// Seconds the system has been stepped for (the sum of the delta times).
		float GetElapsedSeconds() const { return static_cast<float>(m_dElapsedSeconds); }

		// The i-th LIVE particle, or the empty particle (with the reason logged).
		// TryGetParticle is the quiet form a render loop uses.
		const Particle& GetParticle(uint32 uParticleIndex) const;
		bool TryGetParticle(uint32 uParticleIndex, Particle& outParticle) const;

		// Bulk copy of the live particles: writes at most uMaxParticleCount
		// particles of k_nParticleFloatStride floats each and returns how many it
		// wrote, so a caller can never overrun a buffer it sized itself.
		uint32 CopyAliveParticles(float* pOutValues, uint32 uMaxParticleCount) const;

	private:
		// ---- The stages of a step ----

		// Gravity, drag and the semi-implicit position update, plus the age.
		void IntegrateAliveParticles(float fDeltaSeconds);

		// Colour and size from the age, between the start and the end values.
		void UpdateParticleAppearance();

		// Gives the slots of the particles that outlived their lifetime back.
		void RetireExpiredParticles();

		// Spawns floor(rate * dt) particles, counting what the cap refused.
		void EmitParticles(float fDeltaSeconds);

		// Fills one pool slot with a freshly born particle.
		void SpawnParticle(Particle& outParticle);

		// ---- Deterministic randomness ----
		float NextFloat01();
		Vector3 GetRandomUnitVector();

		// The pool: m_uCapacity slots, of which the FIRST m_uAliveCount are alive.
		ArrayList<Particle> m_Particles;

		uint32 m_uCapacity = 0;
		uint32 m_uAliveCount = 0;
		uint32 m_uEmittedCount = 0;
		uint32 m_uDroppedCount = 0;
		bool m_bHasReportedDroppedEmissions = false;

		// Emission and time are integrated in DOUBLE: the fractional particle a
		// rate produces is carried into the next step instead of being lost, which
		// is what makes the total exactly floor(rate * elapsed time).
		double m_dEmissionAccumulator = 0.0;
		double m_dElapsedSeconds = 0.0;

		uint32 m_uSeed = k_nDefaultSeed;
		uint32 m_uRandomState = k_nDefaultSeed;

		Vector3 m_EmitterPosition = Vector3::Zero;
		ParticleEmitterShape m_eEmitterShape = ParticleEmitterShape::Point;
		float m_fEmitterRadius = 1.0f;
		Vector3 m_EmitterExtents = Vector3(0.5f, 0.5f, 0.5f);
		float m_fMinimumInitialSpeed = 0.0f;
		float m_fMaximumInitialSpeed = 0.0f;

		Vector3 m_Gravity = Vector3(0.0f, k_fEarthGravity, 0.0f);
		float m_fDrag = 0.0f;

		Vector4 m_StartColor = Vector4::One;
		Vector4 m_EndColor = Vector4::One;
		float m_fStartSize = 1.0f;
		float m_fEndSize = 1.0f;

		float m_fMinimumLifetimeSeconds = 1.0f;
		float m_fMaximumLifetimeSeconds = 1.0f;
		float m_fEmissionRate = 0.0f;
	};
#pragma warning(pop)
}
