#pragma once

#include "Core/Core.h"
#include "RHI/IGraphics.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// GraphicsBackendFactory
	// -------------------------------------------------------------------------
	// The ONE way to obtain a graphics backend.
	//
	// RHI owns its Vulkan implementation PRIVATELY (Internal/RHI/Vulkan): every
	// Vulkan type, device, swapchain and platform surface setup stays behind the
	// IGraphics interface declared here, so no other module includes vulkan.h
	// through this module and the RHI boundary is real.
	//
	// THE POLICY: the selection reads the VALIDATED graphics setting the host
	// published in Core (EngineSettings::Graphics.sBackend, checked once during
	// EngineHost_Initialize), so the backend a run gets is the one its
	// configuration named and the choice lives in RHI instead of in its caller.
	//
	// OWNERSHIP: the caller owns the returned object; the host transfer into its
	// owning pointer is the same transfer as before the restructure.
	//
	// Returns nullptr when the configured backend is not one this build
	// implements. The caller reports that and stops instead of dereferencing it.
	// -------------------------------------------------------------------------
	RUNTIME_API IGraphics* CreateGraphicsBackend();
}
