#pragma once

#include "Core/Core.h"
#include "RHI/IGraphics.h"

namespace Vsp
{
	// The caller owns the Vulkan backend through the graphics interface.
	RUNTIME_API IGraphics* CreateGraphicsBackend();
}
