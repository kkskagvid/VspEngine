#pragma once

#include "Core/Core.h"
#include "Core/String/String.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// ScriptBackend
	// -------------------------------------------------------------------------
	// THE INTERMEDIATE LAYER between the C++ engine core and the managed (C#)
	// side. The engine never includes a hosting header, never touches a managed
	// function pointer and never learns an assembly name: it asks this layer for
	// a script instance and calls one lifecycle verb on the opaque handle it got
	// back.
	//
	// Everything that crosses this boundary is an engine type (String, a
	// uint32, an opaque void* handle). Not one nethost/hostfxr type appears in
	// this header, which is what lets a module depend on "the script backend"
	// instead of on "the .NET host": swapping the managed runtime stops at
	// Src/ScriptBackend.cpp, the ONE translation unit that includes the host's
	// bridge table and forwards every call to it.
	//
	// Direction 1 - engine -> script backend: Initialize/LoadAssembly/Shutdown
	// own the managed runtime; the script-lifecycle calls drive one instance.
	// Direction 2 - script backend -> managed: the forwarding implementation.
	//
	// Handles are opaque on purpose: the engine only passes one back to the call
	// it came from (or to DestroyScriptInstance), so the managed object can
	// change shape without a native rebuild.
	// -------------------------------------------------------------------------
	class RUNTIME_API ScriptBackend
	{
	public:
		static ScriptBackend& Get();

		// Starts the managed runtime (nethost -> hostfxr -> runtimeconfig) and
		// fetches the managed bridge table from the bootstrap assembly - the
		// FIRST assembly of the manifest, the one that exports the bridge
		// contract. False names the reason in outErrorText.
		bool Initialize(
			const String& sRuntimeConfigPath,
			const String& sDotNetRootPath,
			const String& sBootstrapAssemblyPath,
			String& outErrorText);

		// Loads one further managed assembly into the runtime the bridge owns.
		// The manifest defines the list and its order; this layer does not
		// interpret the names.
		bool LoadAssembly(const String& sAssemblyPath, String& outErrorText);

		// Closes the runtime. Every managed script instance must have been
		// destroyed first: they live in the load context being closed.
		void Shutdown();

		bool IsInitialized() const;

		// Renders one frame through the managed frame driver.
		void CallRenderFrame();

		// Lets the managed render pipeline release the graphics resources it
		// created through the wrapped graphics API. Called while the runtime is
		// still alive, before the host shuts it down.
		void ReleaseRenderPipeline();

		// -------- Script lifecycle ------------------------------------------
		// The managed side declares its concrete ScriptBehaviour types; the
		// native side enumerates them and creates one instance of each, giving
		// every instance the native handles of the scene objects it addresses.
		// No type name, no handle and no id is interpreted here - they are
		// passed through unchanged.

		int32 GetScriptTypeCount() const;

		// The assembly-qualified name of one declared type; empty when the
		// index is out of range or the runtime is not up.
		String GetScriptTypeName(int32 nTypeIndex) const;

		// Creates one script instance and returns its managed handle, or nullptr
		// when the managed side refused (or the runtime is not up). The native
		// handles stay native-side data; they are handed over once, here.
		void* CreateScriptInstance(
			int32 nInstanceId,
			uint32 uGameObjectHandle,
			uint32 uTransformHandle,
			uint32 uComponentHandle,
			const String& sTypeName) const;

		void CallScriptInit(void* pManagedHandle) const;
		void CallScriptStart(void* pManagedHandle) const;
		void CallScriptUpdate(void* pManagedHandle) const;
		void CallScriptLateUpdate(void* pManagedHandle) const;
		void CallScriptPhysicsUpdate(void* pManagedHandle, float fFixedDeltaSeconds) const;

		// Destroys the managed instance the handle addresses. The handle is
		// invalid afterwards; the caller owns the native scene objects.
		void DestroyScriptInstance(void* pManagedHandle) const;

		// Tells the managed side that SHUTDOWN STARTED, exactly once, before any
		// script instance is destroyed. The managed handler releases the game
		// module and the code paths that must not outlive the run; it is
		// idempotent, so the host may call this and the managed teardown may run
		// again as part of the ordered shutdown. A no-op when the runtime is not
		// up. The reason is an EngineHost exit-reason value.
		void NotifyAppExit(int32 nExitReason);

	private:
		friend class EngineServices;

		ScriptBackend() = default;
	};
}
