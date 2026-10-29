#pragma once

#include "Core/Core.h"
#include "RHI/IGraphics.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// VulkanRHI
	// -------------------------------------------------------------------------
	// The only public surface of the Vulkan backend: create ONE IGraphics
	// backend. Every Vulkan type, device, swapchain and allocator stays in the
	// module's Internal/ headers, so no other module can include vulkan.h through
	// this module and the RHI boundary is real.
	//
	// EngineHost selects the backend here (the manifest/engine.json names the
	// backend; today "vulkan" is the only implementation).
	// -------------------------------------------------------------------------
	RUNTIME_API IGraphics* CreateVulkanBackend();
}
