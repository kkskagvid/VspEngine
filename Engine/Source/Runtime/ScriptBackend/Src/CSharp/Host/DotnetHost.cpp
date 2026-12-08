#include "Core/RuntimePCH.h"

#include <cstdio>
#include <cstring>
#include <string>
#include <vector>

#include "Core/EngineServices.h"
#include "Core/EngineSettings.h"
#include "Core/Logging/Log.h"
#include "Core/PlatformMisc.h"
#include "Core/String/StringFormat.h"
#include "Core/VspPathBuilder.h"
#include "ScriptBackend/DotnetHost.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "DotnetHost";

	// The environment variable hostfxr reads when it has to locate the runtime
	// without being handed a root. The configured private root is exported as it,
	// so EVERY runtime lookup in this process - hostfxr's own default probing and
	// a managed module that starts a tool - resolves against the shipped runtime
	// rather than against whatever .NET the machine happens to have installed.
	static constexpr const char* kDotNetRootVariableName = "DOTNET_ROOT";

	// True when pPathUtf16 is inside pRootUtf16 (or is it): the check that the
	// hostfxr the process loaded is the one the configuration named. A path
	// prefix is compared on whole directory units, so "C:\dotnet2" is not
	// inside "C:\dotnet", and the comparison is case-insensitive because these
	// are Windows paths.
	static bool IsPathUnderRoot(const wchar_t* pPathUtf16, const wchar_t* pRootUtf16)
	{
		if (pPathUtf16 == nullptr || pRootUtf16 == nullptr)
		{
			return false;
		}

		std::wstring pathText(pPathUtf16);
		std::wstring rootText(pRootUtf16);
		while (!rootText.empty() && (rootText.back() == L'\\' || rootText.back() == L'/'))
		{
			rootText.pop_back();
		}
		if (rootText.empty() || pathText.size() < rootText.size())
		{
			return false;
		}
		if (_wcsnicmp(pathText.c_str(), rootText.c_str(), rootText.size()) != 0)
		{
			return false;
		}
		return pathText.size() == rootText.size() ||
			pathText[rootText.size()] == L'\\' ||
			pathText[rootText.size()] == L'/';
	}

	// Every name and count below comes from the script backend's settings -
	// engine.yaml's "scripting" section (Core/EngineSettings.h). The section key
	// keeps its historical name because configuration is outside the rename; the
	// managed bridge TYPE is still a contract with the first manifest assembly,
	// but the contract's spelling is configuration.

	// Formats a 32-bit value as an 8-digit hexadecimal string for error text.
	static String FormatHex(int32 nValue)
	{
		char sBuffer[32];
		snprintf(sBuffer, sizeof(sBuffer), "%08X", static_cast<uint32>(nValue));
		return String(sBuffer);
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
		const String& sRuntimeConfigPath,
		const String& sDotNetRootPath,
		const String& sBootstrapAssemblyPath,
		String& outErrorText)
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

		// THE PRIVATE RUNTIME IS CONFIGURATION, NOT A FALLBACK. The configured
		// root is what nethost and hostfxr are loaded from and what the process
		// exports as DOTNET_ROOT; an empty one is refused here instead of letting
		// hostfxr find the machine's own .NET - a run that silently executes on a
		// different runtime is exactly the deployment mistake this check exists
		// to stop.
		if (sDotNetRootPath.IsEmpty())
		{
			outErrorText = "DotnetHost was handed no .NET runtime root; the run cannot use a machine-wide runtime implicitly.";
			LOG_ERROR(kLogTag, "{}", outErrorText.GetData());
			return false;
		}

		PlatformMisc::SetEnvironmentVariableValue(kDotNetRootVariableName, sDotNetRootPath);

		if (!LoadNetHostLibrary(sDotNetRootPath, outErrorText))
		{
			return false;
		}

		if (!LoadHostFxrLibrary(sDotNetRootPath, outErrorText))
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

	bool DotnetHost::LoadNetHostLibrary(const String& sDotNetRootPath, String& outErrorText)
	{
		const ScriptBackendSettings& settings = EngineSettings::Get().ScriptBackend;
		VspPathBuilder netHostPath(sDotNetRootPath);
		netHostPath.Append(settings.sHostDirectoryName);
		const String sNetHostFilePath = netHostPath.ToPathWith(settings.sNetHostLibraryFileName);

		m_hNetHostLibrary = PlatformMisc::LoadDynamicLibrary(sNetHostFilePath);
		if (m_hNetHostLibrary == nullptr)
		{
			outErrorText = "Failed to load " + EngineSettings::Get().ScriptBackend.sNetHostLibraryFileName + " from " + sNetHostFilePath;
			return false;
		}
		return true;
	}

	bool DotnetHost::LoadHostFxrLibrary(const String& sDotNetRootPath, String& outErrorText)
	{
		auto pGetHostFxrPathFn = reinterpret_cast<GetHostFxrPathFn>(
			PlatformMisc::GetDynamicLibraryFunction(m_hNetHostLibrary, "get_hostfxr_path"));
		if (pGetHostFxrPathFn == nullptr)
		{
			outErrorText = "nethost.dll does not export get_hostfxr_path.";
			return false;
		}

		// ASK NETHOST FOR THE CONFIGURED ROOT'S hostfxr, not for "a" hostfxr.
		// get_hostfxr_path takes the root explicitly here, so nethost cannot fall
		// back to the machine's own .NET when the shipped runtime is broken; a
		// mismatch then fails the bootstrap with one clear line instead of running
		// the game on a runtime the build never tested.
		ArrayList<wchar_t> dotNetRootUtf16 = sDotNetRootPath.ToWideText();
		get_hostfxr_parameters hostFxrParameters = {};
		hostFxrParameters.size = sizeof(hostFxrParameters);
		hostFxrParameters.dotnet_root = dotNetRootUtf16.GetData();

		wchar_t sHostFxrPathBuffer[2048] = {};
		size_t nBufferSize = 2048;
		const int32 nResult = pGetHostFxrPathFn(sHostFxrPathBuffer, &nBufferSize, &hostFxrParameters);
		if (nResult != 0)
		{
			outErrorText = "get_hostfxr_path failed for the configured .NET root '" + sDotNetRootPath +
				"' with error code 0x" + FormatHex(nResult) + "; the shipped runtime is not usable.";
			LOG_ERROR(kLogTag, "{}", outErrorText.GetData());
			return false;
		}

		// AND VERIFY the answer: the loaded hostfxr must live inside the root the
		// configuration named.
		if (!IsPathUnderRoot(sHostFxrPathBuffer, dotNetRootUtf16.GetData()))
		{
			outErrorText = "hostfxr resolved outside the configured .NET root: '" + String(sHostFxrPathBuffer) +
				"' is not inside '" + sDotNetRootPath + "'.";
			LOG_ERROR(kLogTag, "{}", outErrorText.GetData());
			return false;
		}

		m_hHostFxrLibrary = PlatformMisc::LoadDynamicLibrary(String(sHostFxrPathBuffer));
		if (m_hHostFxrLibrary == nullptr)
		{
			outErrorText = "Failed to load hostfxr.dll from " + String(sHostFxrPathBuffer);
			return false;
		}

		LOG_INFO(kLogTag, "Resolved the configured .NET root '{}' (hostfxr: '{}').",
			sDotNetRootPath.GetData(), String(sHostFxrPathBuffer).GetData());
		return true;
	}

	bool DotnetHost::InitializeHostFxrRuntime(const String& sRuntimeConfigPath, String& outErrorText)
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

	// One clear line's worth of explanation for a refused table. Every mismatch
	// names what the configuration managed bridge advertised and what this build
	// requires, so a mismatch is a restage instruction rather than a puzzle.
	static String ExplainBridgeTableFailure(
		const ManagedBridgeDetail::BridgeTableValidation& validation,
		const ScriptBackendSettings& settings)
	{
		switch (validation.eStatus)
		{
		case ManagedBridgeDetail::BridgeTableStatus::TableTooSmall:
			return VspFormat::Format(
				"the bridge table is shorter than the contract ({} slot(s) configured, {} required)",
				settings.uBridgeFunctionCount, static_cast<uint32>(ManagedBridgeDetail::kBridgeTableSlotCount));
		case ManagedBridgeDetail::BridgeTableStatus::AdvertisedCountMismatch:
			return VspFormat::Format(
				"the managed bridge returned a table of {} slot(s); this build requires {}",
				validation.nAdvertisedTableSlotCount, static_cast<uint32>(ManagedBridgeDetail::kBridgeTableSlotCount));
		case ManagedBridgeDetail::BridgeTableStatus::ProtocolVersionMismatch:
			return VspFormat::Format(
				"the managed bridge speaks protocol version {} but this build speaks {}",
				validation.nAdvertisedVersion, ManagedBridgeDetail::kBridgeProtocolVersion);
		case ManagedBridgeDetail::BridgeTableStatus::SlotCountMismatch:
			return VspFormat::Format(
				"the managed bridge advertises {} function slot(s) but this build's contract has {}",
				validation.nAdvertisedFunctionSlotCount, static_cast<uint32>(ManagedBridgeDetail::kBridgeFunctionSlotCount));
		case ManagedBridgeDetail::BridgeTableStatus::NullFunctionSlot:
			return VspFormat::Format(
				"the managed bridge left the '{}' function slot null",
				validation.pFailingSlotName != nullptr ? validation.pFailingSlotName : "unnamed");
		default:
			return String("the bridge table is not usable");
		}
	}

	bool DotnetHost::LoadManagedEntryPoints(const String& sBootstrapAssemblyPath, String& outErrorText)
	{
		const ScriptBackendSettings& settings = EngineSettings::Get().ScriptBackend;

		// THE PROTOCOL IS CHECKED BEFORE ANYTHING MANAGED IS CALLED. The version
		// and the capacity are native configuration (engine.yaml's scripting
		// section); a run directory staged from another build is refused here with
		// one line, not at the first managed call.
		if (settings.uBridgeProtocolVersion != static_cast<uint32>(ManagedBridgeDetail::kBridgeProtocolVersion))
		{
			outErrorText = VspFormat::Format(
				"scripting.bridgeProtocolVersion is {} but this build speaks {}; restage the run directory (engine.yaml and Engine.Managed.dll must come from the same build).",
				settings.uBridgeProtocolVersion, static_cast<uint32>(ManagedBridgeDetail::kBridgeProtocolVersion));
			LOG_ERROR(kLogTag, "{}", outErrorText.GetData());
			return false;
		}

		if (settings.uBridgeFunctionCount < static_cast<uint32>(ManagedBridgeDetail::kBridgeTableSlotCount))
		{
			outErrorText = VspFormat::Format(
				"scripting.bridgeFunctionCount is {} but this build's bridge table has {} slots; restage the run directory.",
				settings.uBridgeFunctionCount, static_cast<uint32>(ManagedBridgeDetail::kBridgeTableSlotCount));
			LOG_ERROR(kLogTag, "{}", outErrorText.GetData());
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

		// THE TABLE IS SIZED FROM CONFIGURATION and handed to the bootstrap with
		// its capacity, so the managed side can write what fits and answer with
		// the count this build needs. The layout itself (version, slot count,
		// slot order) is the single description in BridgeFunctions.h.
		std::vector<void*> functionTable(static_cast<size_t>(settings.uBridgeFunctionCount), nullptr);
		const int32 nAdvertisedTableSlotCount = m_BridgeFunctions.GetBridgeFunctionTable(
			functionTable.data(), static_cast<int32>(functionTable.size()));

		// VALIDATE EVERYTHING BEFORE CALLING ANYTHING. The validation reads the
		// envelope and all slot pointers; a bad version, a short table or a null
		// slot is refused here with ONE log line naming the reason, and no slot
		// pointer is ever invoked.
		const ManagedBridgeDetail::BridgeTableValidation validation =
			ManagedBridgeDetail::ValidateBridgeTable(
				functionTable.data(), functionTable.size(), nAdvertisedTableSlotCount, m_BridgeFunctions);
		if (validation.eStatus != ManagedBridgeDetail::BridgeTableStatus::Valid || !m_BridgeFunctions.IsComplete())
		{
			outErrorText = "The managed bridge table was refused: " + ExplainBridgeTableFailure(validation, settings);
			LOG_ERROR(kLogTag, "{}", outErrorText.GetData());
			m_BridgeFunctions = BridgeFunctions();
			return false;
		}

		return true;
	}

	bool DotnetHost::LoadAssembly(const String& sAssemblyPath, String& outErrorText)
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
		String& outErrorText)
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
			String sMethodName(pMethodNameUtf16);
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