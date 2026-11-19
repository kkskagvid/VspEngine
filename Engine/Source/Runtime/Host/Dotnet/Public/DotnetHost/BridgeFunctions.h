#pragma once

#include <cstdint>

#include <nethost.h>
#include <hostfxr.h>
#include <coreclr_delegates.h>

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// BridgeFunctions
	// -------------------------------------------------------------------------
	// Raw function pointers into the managed bridge (VspEngine.NativeBridge in
	// Engine.Managed.dll), fetched through hostfxr's
	// load_assembly_and_get_function_pointer. Every managed entry point is
	// marked [UnmanagedCallersOnly], so the pointers follow the platform calling
	// convention (CORECLR_DELEGATE_CALLTYPE == the native default on x64).
	//
	// OWNERSHIP: this header belongs to DotnetHost, which must not know any
	// business system. Every value that crosses the boundary is a plain C type;
	// scene handles travel as uint32, managed handles as void*, strings as
	// UTF-16 arrays. The script-instance semantics live in Interop/ScriptHost,
	// not here.
	//
	// ASSEMBLY MODEL: the host does not hardcode an assembly name. The first
	// assembly in the manifest is the bootstrap that exports this table;
	// LoadAssembly loads any further assembly (Engine.Managed.UI.dll,
	// GameAssembly.dll, Editor.dll, ...) into the same load context.
	// -------------------------------------------------------------------------

	namespace ManagedBridgeDetail
	{
		// Collects every entry point in one call, so there is exactly ONE loaded
		// copy of the managed bridge assembly.
		using GetBridgeFunctionTableFn = void (CORECLR_DELEGATE_CALLTYPE*)(
			void** ppFunctionTable);

		// Loads an assembly into the bridge's own load context. Returns 1 on
		// success, 0 on failure (exceptions never cross the boundary).
		using LoadAssemblyFn = int32 (CORECLR_DELEGATE_CALLTYPE*)(
			const char_t* pAssemblyPathUtf16);

		// Creates one script instance. Handles and ids are generated on the
		// native side; the returned pointer is the managed object's GCHandle.
		using CreateInstanceFn = void* (CORECLR_DELEGATE_CALLTYPE*)(
			int32 nInstanceId,
			uint32 uGameObjectHandle,
			uint32 uTransformHandle,
			uint32 uComponentHandle,
			const char_t* pTypeNameUtf16);

		using GetScriptTypeCountFn = int32 (CORECLR_DELEGATE_CALLTYPE*)();
		using GetScriptTypeNameFn = void (CORECLR_DELEGATE_CALLTYPE*)(
			int32 nTypeIndex,
			char_t* pBufferUtf16,
			int32 nBufferCapacityUnits);

		using CallOnInitFn = void (CORECLR_DELEGATE_CALLTYPE*)(void* pManagedHandle);
		using CallOnStartFn = void (CORECLR_DELEGATE_CALLTYPE*)(void* pManagedHandle);
		using CallOnUpdateFn = void (CORECLR_DELEGATE_CALLTYPE*)(void* pManagedHandle);
		using DestroyInstanceFn = void (CORECLR_DELEGATE_CALLTYPE*)(void* pManagedHandle);

		// Renders one frame through the managed frame driver.
		using CallRenderFrameFn = void (CORECLR_DELEGATE_CALLTYPE*)();

		// Lets the managed render pipeline release its graphics resources.
		using ReleaseRenderPipelineFn = void (CORECLR_DELEGATE_CALLTYPE*)();

		using CallOnLateUpdateFn = void (CORECLR_DELEGATE_CALLTYPE*)(void* pManagedHandle);
		using CallOnPhysicsUpdateFn = void (CORECLR_DELEGATE_CALLTYPE*)(void* pManagedHandle, float fFixedDeltaSeconds);
	}

	struct BridgeFunctions
	{
		ManagedBridgeDetail::GetBridgeFunctionTableFn GetBridgeFunctionTable = nullptr;
		ManagedBridgeDetail::LoadAssemblyFn LoadAssembly = nullptr;
		ManagedBridgeDetail::CreateInstanceFn CreateInstance = nullptr;
		ManagedBridgeDetail::GetScriptTypeCountFn GetScriptTypeCount = nullptr;
		ManagedBridgeDetail::GetScriptTypeNameFn GetScriptTypeName = nullptr;
		ManagedBridgeDetail::CallOnInitFn CallOnInit = nullptr;
		ManagedBridgeDetail::CallOnStartFn CallOnStart = nullptr;
		ManagedBridgeDetail::CallOnUpdateFn CallOnUpdate = nullptr;
		ManagedBridgeDetail::DestroyInstanceFn DestroyInstance = nullptr;
		ManagedBridgeDetail::CallRenderFrameFn CallRenderFrame = nullptr;
		ManagedBridgeDetail::ReleaseRenderPipelineFn ReleaseRenderPipeline = nullptr;
		ManagedBridgeDetail::CallOnLateUpdateFn CallOnLateUpdate = nullptr;
		ManagedBridgeDetail::CallOnPhysicsUpdateFn CallOnPhysicsUpdate = nullptr;

		bool IsComplete() const
		{
			return GetBridgeFunctionTable != nullptr && LoadAssembly != nullptr &&
				CreateInstance != nullptr && GetScriptTypeCount != nullptr &&
				GetScriptTypeName != nullptr && CallOnInit != nullptr &&
				CallOnStart != nullptr && CallOnUpdate != nullptr &&
				DestroyInstance != nullptr && CallRenderFrame != nullptr &&
				ReleaseRenderPipeline != nullptr && CallOnLateUpdate != nullptr &&
				CallOnPhysicsUpdate != nullptr;
		}
	};
}
