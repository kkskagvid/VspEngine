#include "Core/RuntimePCH.h"

#include <cstring>

#include "Core/EngineServices.h"
#include "Core/Logging/Log.h"
#include "Core/String/StringFormat.h"
#include "ScriptBackend/DotnetHost.h"
#include "ScriptBackend/ScriptBackend.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "ScriptBackend";
	// -------------------------------------------------------------------------
	// This translation unit is the SEAM of the C++/C# decoupling.
	//
	// It is the only place in the engine that includes the hosting bridge table
	// (DotnetHost/BridgeFunctions.h, reached through DotnetHost/DotnetHost.h) and
	// the only place that names a managed entry point. Every other module - the
	// Interop C ABI, the EngineRuntime aggregation layer, the game engine - sees
	// ScriptBackend.h and nothing behind it. That is what "the two sides interact
	// only through the intermediate layer" means in code: deleting this file
	// would break the build in exactly one place, and no engine module would even
	// know that the managed side is .NET.
	//
	// The forwarding below is deliberately thin: no policy, no caching, no
	// state. The host already logs every failure and reports it through its out
	// error; the backend only adds the precondition ("the runtime must be up")
	// that its callers would otherwise have to repeat.
	// -------------------------------------------------------------------------

	namespace
	{
		// The bridge table, but only when the managed runtime is actually up.
		// A nullptr means "the backend cannot forward this call (yet)"; every
		// method below treats it as a no-op instead of dereferencing a table
		// fetched from a runtime that was never started.
		const BridgeFunctions* GetReadyBridge()
		{
			DotnetHost& dotnetHost = DotnetHost::Get();
			if (!dotnetHost.IsInitialized())
			{
				return nullptr;
			}

			const BridgeFunctions& bridge = dotnetHost.GetBridgeFunctions();
			return bridge.IsComplete() ? &bridge : nullptr;
		}
	}

	ScriptBackend& ScriptBackend::Get()
	{
		return EngineServices::GetService<ScriptBackend>("ScriptBackend");
	}

	bool ScriptBackend::Initialize(
		const String& sRuntimeConfigPath,
		const String& sDotNetRootPath,
		const String& sBootstrapAssemblyPath,
		String& outErrorText)
	{
		return DotnetHost::Get().Initialize(
			sRuntimeConfigPath, sDotNetRootPath, sBootstrapAssemblyPath, outErrorText);
	}

	bool ScriptBackend::LoadAssembly(const String& sAssemblyPath, String& outErrorText)
	{
		return DotnetHost::Get().LoadAssembly(sAssemblyPath, outErrorText);
	}

	void ScriptBackend::Shutdown()
	{
		DotnetHost::Get().Shutdown();
	}

	bool ScriptBackend::IsInitialized() const
	{
		return DotnetHost::Get().IsInitialized();
	}

	void ScriptBackend::CallRenderFrame()
	{
		const BridgeFunctions* pBridge = GetReadyBridge();
		if (pBridge != nullptr && pBridge->CallRenderFrame != nullptr)
		{
			pBridge->CallRenderFrame();
		}
	}

	void ScriptBackend::ReleaseRenderPipeline()
	{
		const BridgeFunctions* pBridge = GetReadyBridge();
		if (pBridge != nullptr && pBridge->ReleaseRenderPipeline != nullptr)
		{
			pBridge->ReleaseRenderPipeline();
		}
	}

	int32 ScriptBackend::GetScriptTypeCount() const
	{
		const BridgeFunctions* pBridge = GetReadyBridge();
		if (pBridge == nullptr || pBridge->GetScriptTypeCount == nullptr)
		{
			return 0;
		}
		return pBridge->GetScriptTypeCount();
	}

	String ScriptBackend::GetScriptTypeName(int32 nTypeIndex) const
	{
		const BridgeFunctions* pBridge = GetReadyBridge();
		if (pBridge == nullptr || pBridge->GetScriptTypeName == nullptr || nTypeIndex < 0)
		{
			return String();
		}

		// The managed side writes a UTF-16 type name into the buffer the caller
		// owns; the capacity is in CHARACTERS, not bytes, because that is what
		// the managed bridge contract says.
		wchar_t sTypeNameBuffer[512] = {};
		pBridge->GetScriptTypeName(nTypeIndex, sTypeNameBuffer, 512);
		return String(sTypeNameBuffer);
	}

	void* ScriptBackend::CreateScriptInstance(
		int32 nInstanceId,
		uint32 uGameObjectHandle,
		uint32 uTransformHandle,
		uint32 uComponentHandle,
		const String& sTypeName) const
	{
		const BridgeFunctions* pBridge = GetReadyBridge();
		if (pBridge == nullptr || pBridge->CreateInstance == nullptr)
		{
			return nullptr;
		}

		return pBridge->CreateInstance(
			nInstanceId,
			uGameObjectHandle,
			uTransformHandle,
			uComponentHandle,
			sTypeName.ToWideText().GetData());
	}

	void ScriptBackend::CallScriptInit(void* pManagedHandle) const
	{
		const BridgeFunctions* pBridge = GetReadyBridge();
		if (pBridge != nullptr && pBridge->CallOnInit != nullptr && pManagedHandle != nullptr)
		{
			pBridge->CallOnInit(pManagedHandle);
		}
	}

	void ScriptBackend::CallScriptStart(void* pManagedHandle) const
	{
		const BridgeFunctions* pBridge = GetReadyBridge();
		if (pBridge != nullptr && pBridge->CallOnStart != nullptr && pManagedHandle != nullptr)
		{
			pBridge->CallOnStart(pManagedHandle);
		}
	}

	void ScriptBackend::CallScriptUpdate(void* pManagedHandle) const
	{
		const BridgeFunctions* pBridge = GetReadyBridge();
		if (pBridge != nullptr && pBridge->CallOnUpdate != nullptr && pManagedHandle != nullptr)
		{
			pBridge->CallOnUpdate(pManagedHandle);
		}
	}

	void ScriptBackend::CallScriptLateUpdate(void* pManagedHandle) const
	{
		const BridgeFunctions* pBridge = GetReadyBridge();
		if (pBridge != nullptr && pBridge->CallOnLateUpdate != nullptr && pManagedHandle != nullptr)
		{
			pBridge->CallOnLateUpdate(pManagedHandle);
		}
	}

	void ScriptBackend::CallScriptPhysicsUpdate(void* pManagedHandle, float fFixedDeltaSeconds) const
	{
		const BridgeFunctions* pBridge = GetReadyBridge();
		if (pBridge != nullptr && pBridge->CallOnPhysicsUpdate != nullptr && pManagedHandle != nullptr)
		{
			pBridge->CallOnPhysicsUpdate(pManagedHandle, fFixedDeltaSeconds);
		}
	}

	void ScriptBackend::DestroyScriptInstance(void* pManagedHandle) const
	{
		const BridgeFunctions* pBridge = GetReadyBridge();
		if (pBridge != nullptr && pBridge->DestroyInstance != nullptr && pManagedHandle != nullptr)
		{
			pBridge->DestroyInstance(pManagedHandle);
		}
	}

	void ScriptBackend::NotifyAppExit(int32 nExitReason)
	{
		const BridgeFunctions* pBridge = GetReadyBridge();
		if (pBridge != nullptr && pBridge->NotifyAppExit != nullptr)
		{
			pBridge->NotifyAppExit(nExitReason);
		}
	}
}
