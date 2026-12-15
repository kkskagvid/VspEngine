#include "Core/RuntimePCH.h"

#include "RHI/GraphicsBackendFactory.h"
#include "RHI/Vulkan/VulkanRenderer.h"

namespace Vsp
{
	IGraphics* CreateGraphicsBackend()
	{
		return new VulkanRenderer();
	}
}
