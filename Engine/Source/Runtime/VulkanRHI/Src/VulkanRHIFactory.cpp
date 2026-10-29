#include "Core/RuntimePCH.h"

#include "VulkanRHI/VulkanBackend.h"
#include "VulkanRHI/VulkanRenderer.h"

namespace Vsp
{
	IGraphics* CreateVulkanBackend()
	{
		return new VulkanRenderer();
	}
}
