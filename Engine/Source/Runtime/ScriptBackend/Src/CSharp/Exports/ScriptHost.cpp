#include "Core/RuntimePCH.h"

#include "Core/EngineServices.h"
#include "Core/Logging/Log.h"
#include "ScriptBackend/ScriptHost.h"
#include "ScriptBackend/ScriptBackend.h"
#include "Resource/Scene/Component.h"
#include "Resource/Scene/GameObject.h"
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

	void ScriptHost::ResetScriptInstances()
	{
		// Release managed state while the scene and its owners still exist.
		m_AttachedScriptsRunning = false;
		ArrayList<void*> handles;
		for (size_t i = 0; i < m_ScriptInstances.GetSize(); ++i)
		{
			auto& entry = m_ScriptInstances[i];
			if (entry.pManagedHandle) handles.Add(entry.pManagedHandle);
			entry.pManagedHandle = nullptr;
			entry.bHasStarted = false;
			entry.bMissing = false;
		}
		// OnDestroy can change the attachment list.
		for (size_t i = 0; i < handles.GetSize(); ++i)
			ScriptBackend::Get().DestroyScriptInstance(handles[i]);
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

	NativeObjectHandle ScriptHost::AttachScript(NativeObjectHandle owner, const String& typeName)
	{
		auto& scene = Scene::Get();
		if (typeName.IsEmpty()) return 0;
		auto handle = scene.CreateComponent(owner, ComponentKind::Script);
		auto* component = scene.FindComponent(handle);
		if (!component) return 0;
		component->SetScriptTypeName(typeName);
		component->GetMutableRenderState().bIsRenderable = false;
		ScriptInstanceEntry entry;
		entry.uInstanceId = m_nNextInstanceId++;
		entry.uGameObjectHandle = owner;
		entry.uTransformHandle = scene.FindGameObjectTransformHandle(owner);
		entry.uComponentHandle = handle;
		m_ScriptInstances.Add(entry);
		++m_nCreatedInstanceCount;
		return handle;
	}

	bool ScriptHost::CanRun(const ScriptInstanceEntry& entry) const
	{
		if (!m_AttachedScriptsRunning) return false;
		const auto& scene = Scene::Get();
		const auto* owner = scene.FindGameObject(entry.uGameObjectHandle);
		const auto* component = scene.FindComponent(entry.uComponentHandle);
		return owner && owner->IsActiveSelf() && component && component->IsEnabled();
	}

	void ScriptHost::DestroyScriptInstance(ScriptInstanceId id)
	{
		for (size_t i = 0; i < m_ScriptInstances.GetSize(); ++i)
		{
			const auto entry = m_ScriptInstances[i];
			if (entry.uInstanceId != id) continue;
			m_ScriptInstances.RemoveAt(i);
			++m_nDestroyedInstanceCount;
			if (entry.pManagedHandle) ScriptBackend::Get().DestroyScriptInstance(entry.pManagedHandle);
			auto& scene = Scene::Get();
			if (scene.FindComponent(entry.uComponentHandle))
			{
				scene.DestroyComponent(entry.uComponentHandle);
			}
			return;
		}
	}

	void ScriptHost::UpdateAllScripts()
	{
		auto& backend = ScriptBackend::Get();
		if (!backend.IsInitialized()) return;
		// A scene can be replaced or extended by a callback. Never retain a reference
		// to the instance array across managed code or follow a destroyed handle.
		for (size_t i = 0; i < m_ScriptInstances.GetSize();)
		{
			const auto entry = m_ScriptInstances[i];
			auto* component = Scene::Get().FindComponent(entry.uComponentHandle);
			if (!component)
			{
				DestroyScriptInstance(entry.uInstanceId);
				continue;
			}
			++i;
			if (!CanRun(entry) || entry.bMissing) continue;
			if (!entry.pManagedHandle)
			{
				const String name = component->GetScriptTypeName();
				auto* managed = backend.CreateScriptInstance(static_cast<int32>(entry.uInstanceId),
					entry.uGameObjectHandle, entry.uTransformHandle, entry.uComponentHandle, name);
				m_ScriptInstances[i - 1].pManagedHandle = managed;
				if (!managed)
				{
					m_ScriptInstances[i - 1].bMissing = true;
					LOG_WARNING(kLogTag, "Unresolved scene script '{}'.", name.GetData());
					continue;
				}
				CallScriptInit(entry.uInstanceId);
			}
			if (CanRun(entry)) CallScriptStart(entry.uInstanceId);
			if (CanRun(entry)) CallScriptUpdate(entry.uInstanceId);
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
			if (entry.bHasStarted && entry.pManagedHandle && CanRun(entry))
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
			if (entry.bHasStarted && entry.pManagedHandle && CanRun(entry))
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
