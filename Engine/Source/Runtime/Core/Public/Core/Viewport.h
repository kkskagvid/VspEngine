#pragma once

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Viewport
	// -------------------------------------------------------------------------
	// The size of the framebuffer the engine is currently rendering into.
	//
	// It is a Core service on purpose: World's Camera needs the aspect ratio of
	// the target it projects into, but World must not reach into the Render or
	// RHI modules to ask the backend. The renderer PUBLISHES the extent here
	// when it initializes and whenever the swapchain is rebuilt; every module
	// that needs it reads the same numbers.
	// -------------------------------------------------------------------------
	class RUNTIME_API Viewport
	{
	public:
		static void PublishBackbufferExtent(uint32 uWidth, uint32 uHeight);
		static void PublishWindowExtent(uint32 uWidth, uint32 uHeight);

		static uint32 GetBackbufferWidth();
		static uint32 GetBackbufferHeight();

		// Window client area; 0 until the host publishes it.
		static uint32 GetWindowWidth();
		static uint32 GetWindowHeight();

		// Backbuffer aspect ratio, or 1 when the height is 0.
		static float GetBackbufferAspect();
	};
}
