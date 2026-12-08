#include "Core/RuntimePCH.h"

#include "Core/EngineServices.h"
#include "Core/Logging/Log.h"
#include "ScriptBackend/ScriptHost.h"
#include "ScriptBackend/ScriptBackend.h"
#include "Resource/Scene/Component.h"
#include "Resource/Scene/Scene.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "ScriptHost";

	ScriptHost& ScriptHost::Get()
	{
		return EngineServices::GetService<ScriptHost>("ScriptHost");
	}

	ScriptHost::ScriptInstanceEntry* ScriptHost::FindInstanceEntry(ScriptInstanceId uInstanceId)
	{
		for (size_t nIndex = 0; nIndex < m_ScriptInstances.GetSize(); ++nIndex)
		{
			if (m_ScriptInstances[nIndex].uInstanceId == uInstanceId)
			{
				return &m_ScriptInstances[nIndex];
			}
		}
		return nullptr;
	}

	const ScriptHost::ScriptInstanceEntry* ScriptHost::FindInstanceEntry(ScriptInstanceId uInstanceId) const
	{
		for (size_t nIndex = 0; nIndex < m_ScriptInstances.GetSize(); ++nIndex)
		{
			if (m_ScriptInstances[nIndex].uInstanceId == uInstanceId)
			{
				return &m_ScriptInstances[nIndex];
			}
		}
		return nullptr;
	}

	bool ScriptHost::CreateAllScriptInstances(String& outErrorText)
	{
		// The script backend - not a hosting type - is this file's whole view of
		// the managed side: what types exist and how to create one. The hosting
		// bridge table is behind Src/ScriptBackend.cpp and never reaches Interop.
		ScriptBackend& scriptBackend = ScriptBackend::Get();
		if (!scriptBackend.IsInitialized())
		{
			outErrorText = "The script backend is not initialized.";
			return false;
		}

		// NO BEHAVIOURS IS NOT AN ERROR. A game can do all of its work from its
		// IGameModule, and a standalone editor has no ScriptBehaviour at all.
		const int32 nScriptTypeCount = scriptBackend.GetScriptTypeCount();
		if (nScriptTypeCount <= 0)
		{
			LOG_INFO(kLogTag, "The loaded assemblies declare no ScriptBehaviour type; the run has no scripts to create.");
			return true;
		}

		for (int32 nTypeIndex = 0; nTypeIndex < nScriptTypeCount; ++nTypeIndex)
		{
			const String sTypeName = scriptBackend.GetScriptTypeName(nTypeIndex);
			if (sTypeName.IsEmpty())
			{
				LOG_WARNING(kLogTag, "The script backend reported no name for script type {}.", nTypeIndex);
				continue;
			}

			const ScriptInstanceId uInstanceId = CreateScriptInstance(sTypeName);
			if (uInstanceId == 0)
			{
				LOG_WARNING(kLogTag, "Failed to create script instance for type '{}'.", sTypeName.GetData());
			}
		}

		return GetScriptInstanceCount() > 0;
	}

	ScriptInstanceId ScriptHost::CreateScriptInstance(const String& sTypeName)
	{
		ScriptBackend& scriptBackend = ScriptBackend::Get();
		if (!scriptBackend.IsInitialized())
		{
			return 0;
		}

		const ScriptInstanceId uInstanceId = m_nNextInstanceId++;

		// The script's native data lives in the scene: every script instance owns
		// a GameObject (with its Transform) and the script Component attached to
		// it. The managed ScriptBehaviour stores only the three handles.
		Scene& scene = Scene::Get();
		const NativeObjectHandle uGameObjectHandle = scene.CreateGameObject(sTypeName);
		if (uGameObjectHandle == k_nInvalidObjectHandle)
		{
			LOG_ERROR(kLogTag, "Failed to create the game object of script type '{}'.", sTypeName.GetData());
			return 0;
		}

		const NativeObjectHandle uComponentHandle = scene.CreateComponent(uGameObjectHandle, ComponentKind::Script);
		if (uComponentHandle == k_nInvalidObjectHandle)
		{
			scene.DestroyGameObject(uGameObjectHandle);
			return 0;
		}

		Component* pComponent = scene.FindComponent(uComponentHandle);
		if (pComponent != nullptr)
		{
			pComponent->SetScriptTypeName(sTypeName);
		}

		const NativeObjectHandle uTransformHandle = scene.FindGameObjectTransformHandle(uGameObjectHandle);

		void* pManagedHandle = scriptBackend.CreateScriptInstance(
			static_cast<int32>(uInstanceId),
			uGameObjectHandle,
			uTransformHandle,
			uComponentHandle,
			sTypeName);
		if (pManagedHandle == nullptr)
		{
			scene.DestroyGameObject(uGameObjectHandle);
			return 0;
		}

		ScriptInstanceEntry entry;
		entry.uInstanceId = uInstanceId;
		entry.pManagedHandle = pManagedHandle;
		entry.uGameObjectHandle = uGameObjectHandle;
		entry.uTransformHandle = uTransformHandle;
		entry.uComponentHandle = uComponentHandle;
		m_ScriptInstances.Add(entry);
		++m_nCreatedInstanceCount;

		LOG_INFO(kLogTag, "Created script instance with InstanceID {} (game object handle {}).",
			uInstanceId, uGameObjectHandle);
		return uInstanceId;
	}

	void ScriptHost::CallScriptInit(ScriptInstanceId uInstanceId)
	{
		const ScriptInstanceEntry* pEntry = FindInstanceEntry(uInstanceId);
		if (pEntry != nullptr && pEntry->pManagedHandle != nullptr)
		{
			ScriptBackend::Get().CallScriptInit(pEntry->pManagedHandle);
		}
	}

	void ScriptHost::CallScriptStart(ScriptInstanceId uInstanceId)
	{
		ScriptInstanceEntry* pEntry = FindInstanceEntry(uInstanceId);
		if (pEntry == nullptr)
		{
			LOG_ERROR(kLogTag, "CallScriptStart: instance {} is not live.", uInstanceId);
			return;
		}

		if (pEntry->bHasStarted)
		{
			return;
		}

		pEntry->bHasStarted = true;
		if (pEntry->pManagedHandle != nullptr)
		{
			ScriptBackend::Get().CallScriptStart(pEntry->pManagedHandle);
		}
	}

	void ScriptHost::CallScriptUpdate(ScriptInstanceId uInstanceId)
	{
		const ScriptInstanceEntry* pEntry = FindInstanceEntry(uInstanceId);
		if (pEntry != nullptr && pEntry->pManagedHandle != nullptr)
		{
			ScriptBackend::Get().CallScriptUpdate(pEntry->pManagedHandle);
		}
	}

	void ScriptHost::DestroyScriptInstance(ScriptInstanceId uInstanceId)
	{
		const ScriptInstanceEntry* pEntry = FindInstanceEntry(uInstanceId);
		if (pEntry == nullptr)
		{
			return;
		}

		ScriptBackend::Get().DestroyScriptInstance(pEntry->pManagedHandle);

		if (pEntry->uGameObjectHandle != k_nInvalidObjectHandle)
		{
			Scene::Get().DestroyGameObject(pEntry->uGameObjectHandle);
		}

		for (size_t nIndex = 0; nIndex < m_ScriptInstances.GetSize(); ++nIndex)
		{
			if (m_ScriptInstances[nIndex].uInstanceId == uInstanceId)
			{
				m_ScriptInstances.RemoveAt(nIndex);
				++m_nDestroyedInstanceCount;
				break;
			}
		}
	}

	void ScriptHost::UpdateAllScripts()
	{
		if (!ScriptBackend::Get().IsInitialized())
		{
			return;
		}

		for (size_t nIndex = 0; nIndex < m_ScriptInstances.GetSize(); ++nIndex)
		{
			const ScriptInstanceId uInstanceId = m_ScriptInstances[nIndex].uInstanceId;
			CallScriptStart(uInstanceId);
			CallScriptUpdate(uInstanceId);
		}
	}

	void ScriptHost::UpdateAllScriptsLate()
	{
		if (!ScriptBackend::Get().IsInitialized())
		{
			return;
		}

		for (size_t nIndex = 0; nIndex < m_ScriptInstances.GetSize(); ++nIndex)
		{
			const ScriptInstanceEntry& entry = m_ScriptInstances[nIndex];
			if (entry.pManagedHandle != nullptr)
			{
				ScriptBackend::Get().CallScriptLateUpdate(entry.pManagedHandle);
			}
		}
	}

	void ScriptHost::UpdateAllScriptsPhysics(float fFixedDeltaSeconds)
	{
		if (!ScriptBackend::Get().IsInitialized())
		{
			return;
		}

		for (size_t nIndex = 0; nIndex < m_ScriptInstances.GetSize(); ++nIndex)
		{
			const ScriptInstanceEntry& entry = m_ScriptInstances[nIndex];
			if (entry.pManagedHandle != nullptr)
			{
				ScriptBackend::Get().CallScriptPhysicsUpdate(entry.pManagedHandle, fFixedDeltaSeconds);
			}
		}
	}

	void ScriptHost::CallRenderFrame()
	{
		ScriptBackend::Get().CallRenderFrame();
	}

	void ScriptHost::ReleaseRenderPipeline()
	{
		ScriptBackend::Get().ReleaseRenderPipeline();
	}

	void ScriptHost::Shutdown()
	{
		// SNAPSHOT FIRST. DestroyScriptInstance removes the entry from
		// m_ScriptInstances, so walking the LIVE list and destroying in place
		// visits only every second instance: the removal shifts the next element
		// into the index the loop is about to skip past. The ids are copied out
		// before the first destroy and the copy is what the loop walks, so every
		// instance created reaches DestroyScriptInstance exactly once - its
		// managed OnDestroy and GCHandle.Free included - in creation order, and
		// still BEFORE the native objects it references are released (the
		// GameObjects are destroyed inside DestroyScriptInstance).
		ArrayList<ScriptInstanceId> instanceIds;
		instanceIds.Reserve(m_ScriptInstances.GetSize());
		for (size_t nInstanceIndex = 0; nInstanceIndex < m_ScriptInstances.GetSize(); ++nInstanceIndex)
		{
			instanceIds.Add(m_ScriptInstances[nInstanceIndex].uInstanceId);
		}

		for (size_t nInstanceIndex = 0; nInstanceIndex < instanceIds.GetSize(); ++nInstanceIndex)
		{
			DestroyScriptInstance(instanceIds[nInstanceIndex]);
		}

		// Anything left here was never in the snapshot (nothing can add to the
		// live list during Shutdown's own destroys), so this is a genuine
		// leftover rather than the iteration bug above.
		if (!m_ScriptInstances.IsEmpty())
		{
			LOG_WARNING(kLogTag, "Shutdown left {} script instance(s) in the live list; clearing them without a managed destroy.",
				m_ScriptInstances.GetSize());
		}
		m_ScriptInstances.Clear();

		// THE TEARDOWN CHECK. A multi-script run that leaks shows up here as a
		// line instead of as a silent difference the next run inherits.
		if (m_nCreatedInstanceCount != m_nDestroyedInstanceCount)
		{
			LOG_ERROR(kLogTag, "Script teardown is incomplete: {} instance(s) were created and only {} destroyed.",
				m_nCreatedInstanceCount, m_nDestroyedInstanceCount);
		}
		else
		{
			LOG_INFO(kLogTag, "Script teardown complete: {} instance(s) created and destroyed.", m_nCreatedInstanceCount);
		}
	}
}
