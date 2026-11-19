#pragma once

#include "Core/Core.h"
#include "Core/String/VspString.h"
#include "Core/Templates/ArrayList.h"
#include "World/Object.h"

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
		bool CreateAllScriptInstances(VspString& outErrorText);

		// Creates one instance of the given assembly-qualified type name.
		ScriptInstanceId CreateScriptInstance(const VspString& sTypeName);

		void CallScriptInit(ScriptInstanceId uInstanceId);
		void CallScriptStart(ScriptInstanceId uInstanceId);
		void CallScriptUpdate(ScriptInstanceId uInstanceId);
		void DestroyScriptInstance(ScriptInstanceId uInstanceId);

		void UpdateAllScripts();
		void UpdateAllScriptsLate();
		void UpdateAllScriptsPhysics(float fFixedDeltaSeconds);

		// Destroys every instance and its scene objects.
		void Shutdown();

		// Renders one frame through the managed frame driver and lets it release
		// its graphics resources while the backend is still alive.
		void CallRenderFrame();
		void ReleaseRenderPipeline();

		uint32 GetScriptInstanceCount() const { return static_cast<uint32>(m_ScriptInstances.GetSize()); }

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
	};
#pragma warning(pop)
}
