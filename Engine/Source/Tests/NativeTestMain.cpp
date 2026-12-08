// The native test runner: every test that used to run inside the engine at startup
// lives under Engine/Source/Tests and is invoked here, so the shipping runtime
// carries no test entry point.
#include <cstdio>

#include "NativeTestDeclarations.h"
#include "Core/EngineSettings.h"
#include "Physics/PhysicsWorld.h"

namespace
{
	constexpr int32 k_iReportCapacityBytes = 65536;

	int32 RunOne(const char* pName, int32 (*pRun)(char*, int32), int32& nFailedCheckCount)
	{
		char aReport[k_iReportCapacityBytes] = {};
		const int32 nFailed = pRun(aReport, k_iReportCapacityBytes);
		std::printf("=== %s\n%s", pName, aReport);
		if (nFailed < 0)
		{
			std::printf("=== %s: the report did not fit the buffer\n", pName);
			++nFailedCheckCount;
			return -1;
		}
		nFailedCheckCount += nFailed;
		return nFailed;
	}
}

int main()
{
	int32 nFailedCheckCount = 0;

	// A run reads these from engine.yaml; the standalone test image has no staged
	// configuration, so it states the physics defaults its probes rely on.
	Vsp::PhysicsSettings& physics = Vsp::EngineSettings::Get().Physics;
	physics.fMaximumStepSeconds = 0.1f;
	physics.fSleepDelaySeconds = 1.0f;
	physics.fSleepSpeedThreshold = 0.05f;
	physics.fSleepAngularSpeedThreshold = 0.05f;
	physics.fMinimumMass = 0.0001f;
	Vsp::PhysicsWorld::Get().SetSolverIterationCount(8);

	RunOne("Resource", Vsp::RunResourceSelfTest, nFailedCheckCount);
	RunOne("ShaderBindings", Vsp::RunShaderBindingsSelfTest, nFailedCheckCount);
	RunOne("ShadowMatrices", Vsp::RunShadowSelfTest, nFailedCheckCount);
	RunOne("RhiHandles", Vsp::RunRhiHandleSelfTest, nFailedCheckCount);
	RunOne("BridgeProtocol", Vsp::RunBridgeProtocolSelfTest, nFailedCheckCount);
	RunOne("WindowEvents", Vsp::RunWindowEventSelfTest, nFailedCheckCount);
	RunOne("DirectionalLight", Vsp::RunDirectionalLightSelfTest, nFailedCheckCount);
	RunOne("ShaderLibrary", Vsp::RunShaderLibrarySelfTest, nFailedCheckCount);
	RunOne("SceneSlot", Vsp::RunSceneSlotSelfTest, nFailedCheckCount);
	RunOne("PhysicsWorld", Vsp::RunPhysicsWorldSelfTest, nFailedCheckCount);

	std::printf("TOTAL FAILED CHECKS: %d\n", nFailedCheckCount);
	return nFailedCheckCount == 0 ? 0 : 1;
}
