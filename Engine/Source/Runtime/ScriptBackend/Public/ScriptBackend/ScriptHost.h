#pragma once

#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/Templates/ArrayList.h"
#include "Resource/Scene/Object.h"

namespace Vsp
{
	// Non-negative integer handle addressing one managed script instance.
	// 0 means invalid (managed ids start at 1).
	using ScriptInstanceId = uint32;

	// -------------------------------------------------------------------------
	// ScriptHost
	// -------------------------------------------------------------------------
	// The BRIDGE between the engine's scene data and the managed scripts: it
	// creates the native objects a script instance is a reference handle for,
	// asks the managed side to create the instance, and drives the lifecycle
	// (OnInit / OnStart / OnUpdate / OnLateUpdate / OnPhysicsUpdate / OnDestroy).
	//
	// This class lives in Interop - not in the script backend - because it knows
	// the scene and the engine's component model. The script backend only knows
	// how to start the managed runtime and how to drive one opaque instance; the
	// business of "a script is a GameObject plus a Transform plus a Component"
	// belongs to the layer that is allowed to depend on every system.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)
	class RUNTIME_API ScriptHost
	{
	public:
		struct ScriptInstanceEntry
		{
			ScriptInstanceId uInstanceId = 0;
			void* pManagedHandle = nullptr;
			NativeObjectHandle uGameObjectHandle = 0;
			NativeObjectHandle uTransformHandle = 0;
			NativeObjectHandle uComponentHandle = 0;

			// OnStart belongs immediately BEFORE this instance's first OnUpdate.
			bool bHasStarted = false;
		};

		static ScriptHost& Get();

		// Asks the managed bridge for every concrete ScriptBehaviour type and
		// creates one instance of each with a host-generated InstanceID.
		bool CreateAllScriptInstances(String& outErrorText);

		// Creates one instance of the given assembly-qualified type name.
		ScriptInstanceId CreateScriptInstance(const String& sTypeName);

		void CallScriptInit(ScriptInstanceId uInstanceId);
		void CallScriptStart(ScriptInstanceId uInstanceId);
		void CallScriptUpdate(ScriptInstanceId uInstanceId);
		void DestroyScriptInstance(ScriptInstanceId uInstanceId);

		void UpdateAllScripts();
		void UpdateAllScriptsLate();
		void UpdateAllScriptsPhysics(float fFixedDeltaSeconds);

		// Destroys every instance and its scene objects.
		//
		// TEARDOWN COMPLETENESS IS THE CONTRACT: every instance this host created
		// is handed to DestroyScriptInstance exactly once (so the managed OnDestroy
		// runs, the GCHandle is freed and the instance's GameObject goes), and only
		// then is the live list cleared. The list is SNAPSHOTTED first, because
		// DestroyScriptInstance removes itself from the list being walked - walking
		// the live ArrayList in place is what used to skip every second instance.
		// A debug build checks the created/destroyed counters and reports a
		// mismatch, so a future regression is a log line rather than a silent leak.
		void Shutdown();

		// Renders one frame through the managed frame driver and lets it release
		// its graphics resources while the backend is still alive.
		void CallRenderFrame();
		void ReleaseRenderPipeline();

		uint32 GetScriptInstanceCount() const { return static_cast<uint32>(m_ScriptInstances.GetSize()); }

		// Instances this host created and instances it destroyed. They are equal
		// after Shutdown; Shutdown checks that in a debug build and a test can ask
		// at any point.
		uint32 GetCreatedInstanceCount() const { return m_nCreatedInstanceCount; }
		uint32 GetDestroyedInstanceCount() const { return m_nDestroyedInstanceCount; }

		ScriptInstanceId GetScriptInstanceIdAt(uint32 uInstanceIndex) const
		{
			return (uInstanceIndex < m_ScriptInstances.GetSize())
				? m_ScriptInstances[uInstanceIndex].uInstanceId
				: 0;
		}

		NativeObjectHandle GetScriptGameObjectHandleAt(uint32 uInstanceIndex) const
		{
			return (uInstanceIndex < m_ScriptInstances.GetSize())
				? m_ScriptInstances[uInstanceIndex].uGameObjectHandle
				: k_nInvalidObjectHandle;
		}

		ScriptInstanceId GetPrimaryScriptInstanceId() const
		{
			return m_ScriptInstances.IsEmpty() ? 0 : m_ScriptInstances[0].uInstanceId;
		}
		NativeObjectHandle GetPrimaryScriptGameObjectHandle() const
		{
			return m_ScriptInstances.IsEmpty() ? k_nInvalidObjectHandle : m_ScriptInstances[0].uGameObjectHandle;
		}

	private:
		friend class EngineServices;

		ScriptHost() = default;

		ScriptInstanceEntry* FindInstanceEntry(ScriptInstanceId uInstanceId);
		const ScriptInstanceEntry* FindInstanceEntry(ScriptInstanceId uInstanceId) const;

		ArrayList<ScriptInstanceEntry> m_ScriptInstances;
		ScriptInstanceId m_nNextInstanceId = 1;

		// The debug-count of the teardown contract: one increment per instance
		// that entered m_ScriptInstances, one per instance that left it through
		// DestroyScriptInstance. Shutdown reports a mismatch.
		uint32 m_nCreatedInstanceCount = 0;
		uint32 m_nDestroyedInstanceCount = 0;
	};
#pragma warning(pop)
}
