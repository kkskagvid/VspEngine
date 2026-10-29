#include "Core/RuntimePCH.h"

#include "Physics/Physics.h"

namespace Vsp
{
	Vector3 Physics::GetGravity()
	{
		return PhysicsWorld::Get().GetGravity();
	}

	void Physics::SetGravity(const Vector3& Gravity)
	{
		PhysicsWorld::Get().SetGravity(Gravity);
	}

	float Physics::GetFixedTimeStepSeconds()
	{
		return PhysicsWorld::Get().GetFixedTimeStepSeconds();
	}

	void Physics::SetFixedTimeStepSeconds(float fFixedTimeStepSeconds)
	{
		PhysicsWorld::Get().SetFixedTimeStepSeconds(fFixedTimeStepSeconds);
	}

	bool Physics::IsAutoSimulationEnabled()
	{
		return PhysicsWorld::Get().IsAutoSimulationEnabled();
	}

	void Physics::SetAutoSimulationEnabled(bool bEnabled)
	{
		PhysicsWorld::Get().SetAutoSimulationEnabled(bEnabled);
	}

	uint32 Physics::GetLastFrameStepCount()
	{
		return PhysicsWorld::Get().GetLastFrameStepCount();
	}

	uint32 Physics::GetDroppedStepCount()
	{
		return PhysicsWorld::Get().GetDroppedStepCount();
	}

	float Physics::GetAccumulatedTimeSeconds()
	{
		return PhysicsWorld::Get().GetAccumulatedTimeSeconds();
	}

	uint32 Physics::GetSolverIterationCount()
	{
		return PhysicsWorld::Get().GetSolverIterationCount();
	}

	void Physics::SetSolverIterationCount(uint32 uSolverIterationCount)
	{
		PhysicsWorld::Get().SetSolverIterationCount(uSolverIterationCount);
	}

	void Physics::Step(float fDeltaSeconds)
	{
		PhysicsWorld::Get().Step(fDeltaSeconds);
	}

	uint32 Physics::GetContactCount()
	{
		return PhysicsWorld::Get().GetContactCount();
	}

	bool Physics::GetContact(uint32 uContactIndex, PhysicsContact& outContact)
	{
		const PhysicsWorld& world = PhysicsWorld::Get();
		if (uContactIndex >= world.GetContactCount())
		{
			return false;
		}

		outContact = world.GetContact(uContactIndex);
		return true;
	}

	const PhysicsStepStats& Physics::GetStats()
	{
		return PhysicsWorld::Get().GetStats();
	}

	bool Physics::Raycast(
		const Vector3& Origin,
		const Vector3& Direction,
		float fMaximumDistance,
		PhysicsRaycastHit& outHit,
		uint32 uIgnoredGameObjectHandle)
	{
		return PhysicsWorld::Get().Raycast(Origin, Direction, fMaximumDistance, outHit, uIgnoredGameObjectHandle);
	}
}
