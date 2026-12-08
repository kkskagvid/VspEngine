#pragma once

#include "Core/Core.h"

namespace Vsp
{
	int32 RunPhysicsWorldSelfTest(char* pOutUtf8, int32 nCapacityBytes);
	int32 RunSceneSlotSelfTest(char* pOutUtf8, int32 nCapacityBytes);
	int32 RunShaderLibrarySelfTest(char* pOutUtf8, int32 nCapacityBytes);
	int32 RunResourceSelfTest(char* pOutUtf8, int32 nCapacityBytes);
	int32 RunDirectionalLightSelfTest(char* pOutUtf8, int32 nCapacityBytes);
	int32 RunShadowSelfTest(char* pOutUtf8, int32 nCapacityBytes);
	int32 RunRhiHandleSelfTest(char* pOutUtf8, int32 nCapacityBytes);
	int32 RunShaderBindingsSelfTest(char* pOutUtf8, int32 nCapacityBytes);
	int32 RunBridgeProtocolSelfTest(char* pOutUtf8, int32 nCapacityBytes);
	int32 RunWindowEventSelfTest(char* pOutUtf8, int32 nCapacityBytes);
}
