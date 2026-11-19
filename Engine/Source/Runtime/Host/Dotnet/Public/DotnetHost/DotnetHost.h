#pragma once

#include "Core/Core.h"
#include "Core/String/VspString.h"
#include "DotnetHost/BridgeFunctions.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// DotnetHost
	// -------------------------------------------------------------------------
	// Embeds the .NET CoreCLR runtime into the C++ process through the CoreCLR
	// Hosting API (nethost + hostfxr) and owns the managed-assembly loading.
	//
	// It knows NOTHING about the engine's business systems: no scene, no
	// renderer, no editor, no game. Its whole vocabulary is a runtimeconfig
	// path, a .NET root, and a list of assembly paths that the manifest names.
	//
	//   1. loads nethost.dll and asks it for hostfxr.dll,
	//   2. initializes hostfxr against the runtimeconfig.json the host names,
	//   3. loads the FIRST assembly of the manifest and fetches the managed
	//      bridge table from it (the bootstrap contract: the first assembly
	//      exports VspEngine.NativeBridge.GetBridgeFunctionTable),
	//   4. loads every further assembly through that table, in manifest order.
	//
	// The reverse direction (managed -> native) goes through the C ABI exports
	// of the Interop module, which managed code reaches through the single
	// P/Invoke exit in Engine.Managed.dll.
	// -------------------------------------------------------------------------
	class RUNTIME_API DotnetHost
	{
	public:
		static DotnetHost& Get();

		// Loads nethost/hostfxr, starts the runtime and fetches the bridge table
		// from the bootstrap assembly (the first manifest entry).
		bool Initialize(
			const VspString& sRuntimeConfigPath,
			const VspString& sDotNetRootPath,
			const VspString& sBootstrapAssemblyPath,
			VspString& outErrorText);

		// Loads one further managed assembly into the bridge's load context.
		// Returns false when the host is not initialized or the assembly could
		// not be loaded; the reason is written to outErrorText and the log.
		bool LoadAssembly(const VspString& sAssemblyPath, VspString& outErrorText);

		// Lets the managed render pipeline release the graphics resources it
		// created through the wrapped graphics API.
		void ReleaseRenderPipeline();

		// Renders one frame through the managed frame driver.
		void CallRenderFrame();

		bool IsInitialized() const { return m_hHostFxrLibrary != nullptr; }

		const BridgeFunctions& GetBridgeFunctions() const { return m_BridgeFunctions; }

		// Closes the hostfxr context and unloads nethost/hostfxr. The managed
		// instances must have been destroyed by the caller first.
		void Shutdown();

	private:
		friend class EngineServices;

		DotnetHost() = default;

		bool LoadNetHostLibrary(const VspString& sDotNetRootPath, VspString& outErrorText);
		bool LoadHostFxrLibrary(VspString& outErrorText);
		bool InitializeHostFxrRuntime(const VspString& sRuntimeConfigPath, VspString& outErrorText);
		bool LoadManagedEntryPoints(const VspString& sBootstrapAssemblyPath, VspString& outErrorText);

		static bool FetchManagedEntryPoint(
			load_assembly_and_get_function_pointer_fn pLoadAssemblyFunction,
			const wchar_t* pAssemblyPathUtf16,
			const wchar_t* pTypeNameUtf16,
			const wchar_t* pMethodNameUtf16,
			void** ppOutFunction,
			VspString& outErrorText);

		void* m_hNetHostLibrary = nullptr;
		void* m_hHostFxrLibrary = nullptr;
		hostfxr_handle m_RuntimeContext = nullptr;
		load_assembly_and_get_function_pointer_fn m_LoadAssemblyFunction = nullptr;
		BridgeFunctions m_BridgeFunctions;
	};
}
