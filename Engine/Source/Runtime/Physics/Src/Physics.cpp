#include "Core/RuntimePCH.h"

#include "Physics/Physics.h"

namespace Vsp
{
	Vector3 Physics::GetGravity()
	{
		return PhysicsSystem::Get().GetGravity();
	}

	void Physics::SetGravity(const Vector3& Gravity)
	{
		PhysicsSystem::Get().SetGravity(Gravity);
	}

	float Physics::GetFixedTimeStepSeconds()
	{
		return PhysicsSystem::Get().GetFixedTimeStepSeconds();
	}

	void Physics::SetFixedTimeStepSeconds(float fFixedTimeStepSeconds)
	{
		PhysicsSystem::Get().SetFixedTimeStepSeconds(fFixedTimeStepSeconds);
	}

	bool Physics::IsAutoSimulationEnabled()
	{
		return PhysicsSystem::Get().IsAutoSimulationEnabled();
	}

	void Physics::SetAutoSimulationEnabled(bool bEnabled)
	{
		PhysicsSystem::Get().SetAutoSimulationEnabled(bEnabled);
	}

	uint32 Physics::GetLastFrameStepCount()
	{
		return PhysicsSystem::Get().GetLastFrameStepCount();
	}

	uint32 Physics::GetDroppedStepCount()
	{
		return PhysicsSystem::Get().GetDroppedStepCount();
	}

	float Physics::GetAccumulatedTimeSeconds()
	{
		return PhysicsSystem::Get().GetAccumulatedTimeSeconds();
	}

	uint32 Physics::GetSolverIterationCount()
	{
		return PhysicsSystem::Get().GetSolverIterationCount();
	}

	void Physics::SetSolverIterationCount(uint32 uSolverIterationCount)
	{
		PhysicsSystem::Get().SetSolverIterationCount(uSolverIterationCount);
	}

	void Physics::Step(float fDeltaSeconds)
	{
		PhysicsSystem::Get().Step(fDeltaSeconds);
	}

	uint32 Physics::GetContactCount()
	{
		return PhysicsSystem::Get().GetContactCount();
	}

	bool Physics::GetContact(uint32 uContactIndex, PhysicsContact& outContact)
	{
		const PhysicsSystem& world = PhysicsSystem::Get();
		if (uContactIndex >= world.GetContactCount())
		{
			return false;
		}

		outContact = world.GetContact(uContactIndex);
		return true;
	}

	const PhysicsStepStats& Physics::GetStats()
	{
		return PhysicsSystem::Get().GetStats();
	}

	bool Physics::Raycast(
		const Vector3& Origin,
		const Vector3& Direction,
		float fMaximumDistance,
		PhysicsRaycastHit& outHit,
		uint32 uIgnoredGameObjectHandle)
	{
		return PhysicsSystem::Get().Raycast(Origin, Direction, fMaximumDistance, outHit, uIgnoredGameObjectHandle);
	}
}
