#include "Core/RuntimePCH.h"

#include "RHI/GraphicsBackendFactory.h"
#include "Core/EngineSettings.h"
#include "RHI/Vulkan/VulkanRenderer.h"

namespace Vsp
{
	IGraphics* CreateGraphicsBackend()
	{
		const EngineSettings& settings = EngineSettings::Get();

		// The host has already refused a run whose graphics.backend names no
		// implementation; selecting on the same validated value here is what keeps
		// the choice inside RHI instead of in the code that consumes the backend.
		if (settings.Graphics.sBackend.Equals("vulkan"))
		{
			return new VulkanRenderer();
		}

		// An unknown backend is a configuration the host refused before the
		// runtime started; this path exists so a caller in a test can tell the
		// difference between "no device" and "no such backend".
		return nullptr;
	}
}
