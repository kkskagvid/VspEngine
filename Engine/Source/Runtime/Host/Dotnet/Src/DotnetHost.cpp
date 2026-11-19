#include "Core/RuntimePCH.h"

#include <cstdio>
#include <vector>

#include "Core/EngineServices.h"
#include "Core/EngineSettings.h"
#include "Core/Logging/Log.h"
#include "Core/PlatformMisc.h"
#include "Core/VspPathBuilder.h"
#include "DotnetHost/DotnetHost.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "DotnetHost";

	// Every name and count below comes from the script backend's settings -
	// engine.yaml's "scripting" section (Core/EngineSettings.h). The section key
	// keeps its historical name because configuration is outside the rename; the
	// managed bridge TYPE is still a contract with the first manifest assembly,
	// but the contract's spelling is configuration.

	// Formats a 32-bit value as an 8-digit hexadecimal string for error text.
	static VspString FormatHex(int32 nValue)
	{
		char sBuffer[32];
		snprintf(sBuffer, sizeof(sBuffer), "%08X", static_cast<uint32>(nValue));
		return VspString(sBuffer);
	}

	// nethost.h declares but does not typedef the function pointer.
	using GetHostFxrPathFn = int (NETHOST_CALLTYPE*)(
		char_t* pBuffer,
		size_t* pBufferSize,
		const get_hostfxr_parameters* pParameters);

	DotnetHost& DotnetHost::Get()
	{
		return EngineServices::GetService<DotnetHost>("DotnetHost");
	}

	bool DotnetHost::Initialize(
		const VspString& sRuntimeConfigPath,
		const VspString& sDotNetRootPath,
		const VspString& sBootstrapAssemblyPath,
		VspString& outErrorText)
	{
		outErrorText = nullptr;

		if (IsInitialized())
		{
			outErrorText = "DotnetHost is already initialized.";
			return false;
		}

		if (sBootstrapAssemblyPath.IsEmpty())
		{
			outErrorText = "DotnetHost needs the first assembly of the manifest as its bootstrap.";
			return false;
		}

		if (!LoadNetHostLibrary(sDotNetRootPath, outErrorText))
		{
			return false;
		}

		if (!LoadHostFxrLibrary(outErrorText))
		{
			return false;
		}

		if (!InitializeHostFxrRuntime(sRuntimeConfigPath, outErrorText))
		{
			return false;
		}

		if (!LoadManagedEntryPoints(sBootstrapAssemblyPath, outErrorText))
		{
			return false;
		}

		LOG_INFO(kLogTag, "CoreCLR host initialized (bootstrap assembly: {}).", sBootstrapAssemblyPath.GetData());
		return true;
	}

	bool DotnetHost::LoadNetHostLibrary(const VspString& sDotNetRootPath, VspString& outErrorText)
	{
		const ScriptBackendSettings& settings = EngineSettings::Get().ScriptBackend;
		VspPathBuilder netHostPath(sDotNetRootPath);
		netHostPath.Append(settings.sHostDirectoryName);
		const VspString sNetHostFilePath = netHostPath.ToPathWith(settings.sNetHostLibraryFileName);

		m_hNetHostLibrary = PlatformMisc::LoadDynamicLibrary(sNetHostFilePath);
		if (m_hNetHostLibrary == nullptr)
		{
			outErrorText = "Failed to load " + EngineSettings::Get().ScriptBackend.sNetHostLibraryFileName + " from " + sNetHostFilePath;
			return false;
		}
		return true;
	}

	bool DotnetHost::LoadHostFxrLibrary(VspString& outErrorText)
	{
		auto pGetHostFxrPathFn = reinterpret_cast<GetHostFxrPathFn>(
			PlatformMisc::GetDynamicLibraryFunction(m_hNetHostLibrary, "get_hostfxr_path"));
		if (pGetHostFxrPathFn == nullptr)
		{
			outErrorText = "nethost.dll does not export get_hostfxr_path.";
			return false;
		}

		wchar_t sHostFxrPathBuffer[2048] = {};
		size_t nBufferSize = 2048;

		// DOTNET_ROOT is set by the host before initialization, so hostfxr is
		// located next to the shipped runtime.
		const int32 nResult = pGetHostFxrPathFn(sHostFxrPathBuffer, &nBufferSize, nullptr);
		if (nResult != 0)
		{
			outErrorText = "get_hostfxr_path failed with error code 0x" + FormatHex(nResult);
			return false;
		}

		m_hHostFxrLibrary = PlatformMisc::LoadDynamicLibrary(VspString(sHostFxrPathBuffer));
		if (m_hHostFxrLibrary == nullptr)
		{
			outErrorText = "Failed to load hostfxr.dll from " + VspString(sHostFxrPathBuffer);
			return false;
		}
		return true;
	}

	bool DotnetHost::InitializeHostFxrRuntime(const VspString& sRuntimeConfigPath, VspString& outErrorText)
	{
		auto pInitializeForRuntimeConfigFn = reinterpret_cast<hostfxr_initialize_for_runtime_config_fn>(
			PlatformMisc::GetDynamicLibraryFunction(m_hHostFxrLibrary, "hostfxr_initialize_for_runtime_config"));
		auto pGetRuntimeDelegateFn = reinterpret_cast<hostfxr_get_runtime_delegate_fn>(
			PlatformMisc::GetDynamicLibraryFunction(m_hHostFxrLibrary, "hostfxr_get_runtime_delegate"));
		if (pInitializeForRuntimeConfigFn == nullptr || pGetRuntimeDelegateFn == nullptr)
		{
			outErrorText = "hostfxr.dll is missing required exports.";
			return false;
		}

		int32 nResult = pInitializeForRuntimeConfigFn(
			sRuntimeConfigPath.ToWideText().GetData(), nullptr, &m_RuntimeContext);
		if (nResult != 0 || m_RuntimeContext == nullptr)
		{
			outErrorText = "hostfxr_initialize_for_runtime_config failed with error code 0x" + FormatHex(nResult);
			return false;
		}

		nResult = pGetRuntimeDelegateFn(
			m_RuntimeContext, hdt_load_assembly_and_get_function_pointer,
			reinterpret_cast<void**>(&m_LoadAssemblyFunction));
		if (nResult != 0 || m_LoadAssemblyFunction == nullptr)
		{
			outErrorText = "hostfxr_get_runtime_delegate failed with error code 0x" + FormatHex(nResult);
			return false;
		}
		return true;
	}

	bool DotnetHost::LoadManagedEntryPoints(const VspString& sBootstrapAssemblyPath, VspString& outErrorText)
	{
		const ScriptBackendSettings& settings = EngineSettings::Get().ScriptBackend;
		if (settings.uBridgeFunctionCount < 12u)
		{
			outErrorText = "scripting.bridgeFunctionCount must be at least 12 (the managed bridge contract).";
			return false;
		}

		ArrayList<wchar_t> assemblyPathUtf16 = sBootstrapAssemblyPath.ToWideText();
		const wchar_t* pAssemblyPath = assemblyPathUtf16.GetData();

		// Exactly ONE load_assembly_and_get_function_pointer call loads the
		// bootstrap assembly. Every additional call would load another COPY of it
		// (each copy carries its own static state), so the single loaded copy
		// hands the whole entry-point table back in one call.
		void* pFunction = nullptr;
		if (!FetchManagedEntryPoint(
			m_LoadAssemblyFunction,
			pAssemblyPath,
			settings.sBootstrapTypeName.ToWideText().GetData(),
			settings.sBootstrapMethodName.ToWideText().GetData(),
			&pFunction,
			outErrorText))
		{
			return false;
		}
		m_BridgeFunctions.GetBridgeFunctionTable =
			reinterpret_cast<ManagedBridgeDetail::GetBridgeFunctionTableFn>(pFunction);

		// Slot order mirrors NativeBridge.GetBridgeFunctionTable:
		//   0 CreateInstance, 1 GetScriptTypeCount, 2 GetScriptTypeName,
		//   3 CallOnInit, 4 CallOnStart, 5 CallOnUpdate, 6 DestroyInstance,
		//   7 CallRenderFrame, 8 LoadAssembly, 9 ReleaseRenderPipeline,
		//   10 CallOnLateUpdate, 11 CallOnPhysicsUpdate.
		// The table is sized from configuration (scripting.bridgeFunctionCount);
		// the first twelve slots are the contract, extra slots are ignored.
		std::vector<void*> functionTable(settings.uBridgeFunctionCount, nullptr);
		m_BridgeFunctions.GetBridgeFunctionTable(functionTable.data());

		m_BridgeFunctions.CreateInstance = reinterpret_cast<ManagedBridgeDetail::CreateInstanceFn>(functionTable[0]);
		m_BridgeFunctions.GetScriptTypeCount = reinterpret_cast<ManagedBridgeDetail::GetScriptTypeCountFn>(functionTable[1]);
		m_BridgeFunctions.GetScriptTypeName = reinterpret_cast<ManagedBridgeDetail::GetScriptTypeNameFn>(functionTable[2]);
		m_BridgeFunctions.CallOnInit = reinterpret_cast<ManagedBridgeDetail::CallOnInitFn>(functionTable[3]);
		m_BridgeFunctions.CallOnStart = reinterpret_cast<ManagedBridgeDetail::CallOnStartFn>(functionTable[4]);
		m_BridgeFunctions.CallOnUpdate = reinterpret_cast<ManagedBridgeDetail::CallOnUpdateFn>(functionTable[5]);
		m_BridgeFunctions.DestroyInstance = reinterpret_cast<ManagedBridgeDetail::DestroyInstanceFn>(functionTable[6]);
		m_BridgeFunctions.CallRenderFrame = reinterpret_cast<ManagedBridgeDetail::CallRenderFrameFn>(functionTable[7]);
		m_BridgeFunctions.LoadAssembly = reinterpret_cast<ManagedBridgeDetail::LoadAssemblyFn>(functionTable[8]);
		m_BridgeFunctions.ReleaseRenderPipeline = reinterpret_cast<ManagedBridgeDetail::ReleaseRenderPipelineFn>(functionTable[9]);
		m_BridgeFunctions.CallOnLateUpdate = reinterpret_cast<ManagedBridgeDetail::CallOnLateUpdateFn>(functionTable[10]);
		m_BridgeFunctions.CallOnPhysicsUpdate = reinterpret_cast<ManagedBridgeDetail::CallOnPhysicsUpdateFn>(functionTable[11]);

		if (!m_BridgeFunctions.IsComplete())
		{
			outErrorText = "The managed bridge returned an incomplete entry-point table.";
			return false;
		}
		return true;
	}

	bool DotnetHost::LoadAssembly(const VspString& sAssemblyPath, VspString& outErrorText)
	{
		outErrorText = nullptr;
		if (!IsInitialized() || m_BridgeFunctions.LoadAssembly == nullptr)
		{
			outErrorText = "DotnetHost is not initialized.";
			return false;
		}

		// The managed bridge loads the assembly into its own load context - the
		// context that holds the single bridge assembly - so type identity is
		// shared with every module the assembly references.
		const int32 nResult = m_BridgeFunctions.LoadAssembly(sAssemblyPath.ToWideText().GetData());
		if (nResult == 0)
		{
			outErrorText = "Failed to load the managed assembly: " + sAssemblyPath;
			LOG_ERROR(kLogTag, "{}", outErrorText.GetData());
			return false;
		}

		LOG_INFO(kLogTag, "Managed assembly loaded: {}", sAssemblyPath.GetData());
		return true;
	}

	bool DotnetHost::FetchManagedEntryPoint(
		load_assembly_and_get_function_pointer_fn pLoadAssemblyFunction,
		const wchar_t* pAssemblyPathUtf16,
		const wchar_t* pTypeNameUtf16,
		const wchar_t* pMethodNameUtf16,
		void** ppOutFunction,
		VspString& outErrorText)
	{
		const int32 nResult = pLoadAssemblyFunction(
			pAssemblyPathUtf16,
			pTypeNameUtf16,
			pMethodNameUtf16,
			UNMANAGEDCALLERSONLY_METHOD,   // entry points are [UnmanagedCallersOnly]
			nullptr,
			ppOutFunction);

		if (nResult != 0 || *ppOutFunction == nullptr)
		{
			VspString sMethodName(pMethodNameUtf16);
			outErrorText = "Failed to resolve managed entry point '" + sMethodName + "' (error code 0x" + FormatHex(nResult) + ")";
			return false;
		}
		return true;
	}

	void DotnetHost::CallRenderFrame()
	{
		if (IsInitialized() && m_BridgeFunctions.CallRenderFrame != nullptr)
		{
			m_BridgeFunctions.CallRenderFrame();
		}
	}

	void DotnetHost::ReleaseRenderPipeline()
	{
		if (IsInitialized() && m_BridgeFunctions.ReleaseRenderPipeline != nullptr)
		{
			m_BridgeFunctions.ReleaseRenderPipeline();
		}
	}

	void DotnetHost::Shutdown()
	{
		if (m_hHostFxrLibrary != nullptr && m_RuntimeContext != nullptr)
		{
			auto pCloseFn = reinterpret_cast<hostfxr_close_fn>(
				PlatformMisc::GetDynamicLibraryFunction(m_hHostFxrLibrary, "hostfxr_close"));
			if (pCloseFn != nullptr)
			{
				pCloseFn(m_RuntimeContext);
			}
			m_RuntimeContext = nullptr;
		}

		if (m_hHostFxrLibrary != nullptr)
		{
			PlatformMisc::UnloadDynamicLibrary(m_hHostFxrLibrary);
			m_hHostFxrLibrary = nullptr;
		}

		if (m_hNetHostLibrary != nullptr)
		{
			PlatformMisc::UnloadDynamicLibrary(m_hNetHostLibrary);
			m_hNetHostLibrary = nullptr;
		}

		m_LoadAssemblyFunction = nullptr;
		m_BridgeFunctions = BridgeFunctions();
		LOG_INFO(kLogTag, "CoreCLR host shut down.");
	}
}