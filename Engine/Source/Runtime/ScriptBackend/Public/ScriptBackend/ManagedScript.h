#pragma once

#include "Core/String/String.h"
#include "ScriptBackend/ScriptHost.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// ManagedScript
	// -------------------------------------------------------------------------
	// Convenience wrapper binding one C++-side handle to one managed script
	// instance. The SCRIPT BACKEND does the actual work; this class only
	// remembers the non-negative InstanceID and forwards the lifecycle calls
	// through ScriptHost. It includes nothing from the hosting layer, so a
	// module that holds one of these still depends only on the intermediate
	// layer.
	// -------------------------------------------------------------------------
	class ManagedScript
	{
	public:
		ManagedScript() = default;

		~ManagedScript()
		{
			DestroyInstance();
		}

		// Creates the managed instance; false when creation failed (id stays 0).
		bool CreateInstance(const String& sTypeName)
		{
			m_uInstanceId = ScriptHost::Get().CreateScriptInstance(sTypeName);
			return m_uInstanceId != 0;
		}

		void CallInit()
		{
			ScriptHost::Get().CallScriptInit(m_uInstanceId);
		}

		void CallStart()
		{
			ScriptHost::Get().CallScriptStart(m_uInstanceId);
		}

		void CallUpdate()
		{
			ScriptHost::Get().CallScriptUpdate(m_uInstanceId);
		}

		void DestroyInstance()
		{
			if (m_uInstanceId != 0)
			{
				ScriptHost::Get().DestroyScriptInstance(m_uInstanceId);
				m_uInstanceId = 0;
			}
		}

		ScriptInstanceId GetInstanceId() const { return m_uInstanceId; }
		bool IsValid() const { return m_uInstanceId != 0; }

	private:
		ScriptInstanceId m_uInstanceId = 0;
	};
}
