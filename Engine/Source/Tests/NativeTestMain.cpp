// The native test runner: every test that used to run inside the engine at startup
// lives under Engine/Source/Tests and is invoked here, so the shipping runtime
// carries no test entry point.
#include <cstdio>

#include "NativeTestDeclarations.h"
#include "Core/Application.h"
#include "Physics/PhysicsSystem.h"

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

#if defined(_WIN32)
	Vsp::ApplicationArguments args;
	if (!Vsp::Application::ProcessArguments(
		LR"(game.exe --title "Two words" --width=900 --frames 3 --fatal-exit --fixed-delta-time=16 --silent --no-cursor-lock --key 0x41:50 --key=66:10 --mouse -5:4:20 --resize 800x600 --capture "2:C:\out dir\frame.png" --height 600 --log-directory logs --dotnet-root=runtime --runtime-config host.json)", args)
		|| !args.sWindowTitle.Equals("Two words") || args.uWindowWidth != 900 || args.uWindowHeight != 600
		|| !args.sLogDirectory.Equals("logs") || !args.sDotNetRootPath.Equals("runtime")
		|| !args.sRuntimeConfigPath.Equals("host.json")
#if VSP_ENGINE_DEBUG
		|| !args.bFatalExit
		|| args.uMaxFrameCount != 3 || args.fFixedDeltaSeconds != 0.016f || args.bShowErrorDialog || args.bAllowCursorLock
		|| args.KeySimulationSteps.GetSize() != 2 || args.KeySimulationSteps[0].uVirtualKeyCode != 65
		|| args.KeySimulationSteps[1].uStartMilliseconds != 1150
		|| args.MouseSimulationSteps.GetSize() != 1 || args.MouseSimulationSteps[0].nClientX != -5
		|| args.MouseSimulationSteps[0].uStartMilliseconds != 20
		|| args.ResizeSimulationSteps.GetSize() != 1 || args.ResizeSimulationSteps[0].uClientWidth != 800
		|| args.FrameCaptures.GetSize() != 1 || !args.FrameCaptures[0].sFilePath.Equals(R"(C:\out dir\frame.png)")
#else
		|| args.bFatalExit || args.uMaxFrameCount != 0 || args.fFixedDeltaSeconds != 0.0f
		|| !args.bShowErrorDialog || !args.bAllowCursorLock
		|| !args.KeySimulationSteps.IsEmpty() || !args.MouseSimulationSteps.IsEmpty()
		|| !args.ResizeSimulationSteps.IsEmpty() || !args.FrameCaptures.IsEmpty()
#endif
		)
	{
		std::printf("Application argument processing failed\n");
		++nFailedCheckCount;
	}
#endif

	Vsp::PhysicsSystem::Get().Configure({0, -9.81f, 0, 8, 8, 16384, 4096, 1,
		0.05f, 1.0f/60, 0.5f, 0.0001f, 0.05f, 0.5f, 0.08f, 2, 0.25f, 1e-6f});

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
