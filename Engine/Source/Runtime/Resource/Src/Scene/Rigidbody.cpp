#include "Core/RuntimePCH.h"

#include "Resource/Scene/Rigidbody.h"
#include "Resource/Scene/Scene.h"

namespace Vsp
{
	Rigidbody::Rigidbody()
	{
		// Body defaults are configuration (engine.yaml "physics" section); this
		// constructor has no literal of its own.
		const PhysicsSettings& settings = EngineSettings::Get().Physics;
		m_fMass = settings.fDefaultMass;
		m_bIsKinematic = settings.bDefaultKinematic;
		m_bUseGravity = settings.bDefaultUseGravity;
		m_fGravityScale = settings.fDefaultGravityScale;
		m_fLinearDrag = settings.fDefaultLinearDrag;
		m_fAngularDrag = settings.fDefaultAngularDrag;
		m_bFreezeRotation = settings.bDefaultFreezeRotation;
	}

	void Rigidbody::SetOwnerGameObjectHandle(NativeObjectHandle uGameObjectHandle)
	{
		m_uOwnerGameObjectHandle = uGameObjectHandle;
	}

	NativeObjectHandle Rigidbody::GetTransformHandle() const
	{
		return Scene::Get().FindGameObjectTransformHandle(m_uOwnerGameObjectHandle);
	}

	void Rigidbody::SetMass(float fMass)
	{
		// A mass is a positive amount of matter. Zero and below mean "cannot be
		// moved", which is what a static body is, and the inverse mass reports
		// that as 0 rather than as an infinity.
		m_fMass = (fMass > EngineSettings::Get().Physics.fMinimumMass) ? fMass : 0.0f;
		if (m_fMass <= 0.0f)
		{
			// A body without mass cannot be pushed: it is static by definition.
			m_Velocity = Vector3::Zero;
			m_AngularVelocity = Vector3::Zero;
		}
	}

	void Rigidbody::SetKinematic(bool bIsKinematic)
	{
		m_bIsKinematic = bIsKinematic;
		if (bIsKinematic)
		{
			// The simulation does not move a kinematic body, so the velocities it
			// accumulated would only make it look like it was about to.
			m_Velocity = Vector3::Zero;
			m_AngularVelocity = Vector3::Zero;
			m_AccumulatedForce = Vector3::Zero;
		}
		Wake();
	}

	void Rigidbody::SetGravityScale(float fGravityScale)
	{
		m_fGravityScale = (fGravityScale > 0.0f) ? fGravityScale : 0.0f;
		Wake();
	}

	void Rigidbody::SetVelocity(const Vector3& Velocity)
	{
		m_Velocity = Velocity;
		Wake();
	}

	void Rigidbody::SetAngularVelocity(const Vector3& AngularVelocity)
	{
		m_AngularVelocity = AngularVelocity;
		Wake();
	}

	void Rigidbody::SetLinearDrag(float fLinearDrag)
	{
		m_fLinearDrag = (fLinearDrag > 0.0f) ? fLinearDrag : 0.0f;
	}

	void Rigidbody::SetAngularDrag(float fAngularDrag)
	{
		m_fAngularDrag = (fAngularDrag > 0.0f) ? fAngularDrag : 0.0f;
	}

	void Rigidbody::AddForce(const Vector3& Force)
	{
		m_AccumulatedForce += Force;
		Wake();
	}

	void Rigidbody::AddImpulse(const Vector3& Impulse)
	{
		// An impulse is a change of momentum, so it becomes a change of velocity
		// the moment it is applied - scaled by the inverse mass, which makes the
		// same impulse move a light body further than a heavy one.
		const float fInverseMass = GetInverseMass();
		if (fInverseMass <= 0.0f)
		{
			return;
		}

		m_Velocity += Impulse * fInverseMass;
		Wake();
	}

	void Rigidbody::ClearAccumulatedForce()
	{
		m_AccumulatedForce = Vector3::Zero;
	}

	void Rigidbody::Wake()
	{
		m_bIsSleeping = false;
		m_fRestingSeconds = 0.0f;
	}

	void Rigidbody::Sleep()
	{
		m_bIsSleeping = true;
		m_fRestingSeconds = EngineSettings::Get().Physics.fSleepDelaySeconds;
		m_Velocity = Vector3::Zero;
		m_AngularVelocity = Vector3::Zero;
	}

	void Rigidbody::Reset()
	{
		// The defaults are what the constructor read from engine.yaml's "physics"
		// section, so a recycled slot cannot inherit the previous body's mass,
		// velocity, sleep or grounded state.
		const Rigidbody defaults;
		m_uOwnerGameObjectHandle = defaults.m_uOwnerGameObjectHandle;
		m_fMass = defaults.m_fMass;
		m_bIsKinematic = defaults.m_bIsKinematic;
		m_bUseGravity = defaults.m_bUseGravity;
		m_fGravityScale = defaults.m_fGravityScale;
		m_Velocity = defaults.m_Velocity;
		m_AngularVelocity = defaults.m_AngularVelocity;
		m_AccumulatedForce = defaults.m_AccumulatedForce;
		m_bFreezeRotation = defaults.m_bFreezeRotation;
		m_fLinearDrag = defaults.m_fLinearDrag;
		m_fAngularDrag = defaults.m_fAngularDrag;
		m_bIsSleeping = defaults.m_bIsSleeping;
		m_bIsGrounded = defaults.m_bIsGrounded;
		m_fRestingSeconds = defaults.m_fRestingSeconds;
	}

	void Rigidbody::ApplySimulationResult(
		const Vector3& Velocity,
		const Vector3& AngularVelocity,
		float fRestingSeconds,
		bool bIsSleeping,
		bool bIsGrounded)
	{
		m_Velocity = Velocity;
		m_AngularVelocity = AngularVelocity;
		m_fRestingSeconds = fRestingSeconds;
		m_bIsSleeping = bIsSleeping;
		m_bIsGrounded = bIsGrounded;

		// The force of a step is spent by the step that applied it.
		m_AccumulatedForce = Vector3::Zero;
	}
}
