#include "Core/RuntimePCH.h"

#include "Core/Viewport.h"

namespace Vsp
{
	namespace
	{
		uint32& BackbufferWidthStorage() { static uint32 s_uValue = 0u; return s_uValue; }
		uint32& BackbufferHeightStorage() { static uint32 s_uValue = 0u; return s_uValue; }
		uint32& WindowWidthStorage() { static uint32 s_uValue = 0u; return s_uValue; }
		uint32& WindowHeightStorage() { static uint32 s_uValue = 0u; return s_uValue; }
	}

	void Viewport::PublishBackbufferExtent(uint32 uWidth, uint32 uHeight)
	{
		BackbufferWidthStorage() = uWidth;
		BackbufferHeightStorage() = uHeight;
	}

	void Viewport::PublishWindowExtent(uint32 uWidth, uint32 uHeight)
	{
		WindowWidthStorage() = uWidth;
		WindowHeightStorage() = uHeight;
	}

	uint32 Viewport::GetBackbufferWidth() { return BackbufferWidthStorage(); }
	uint32 Viewport::GetBackbufferHeight() { return BackbufferHeightStorage(); }
	uint32 Viewport::GetWindowWidth() { return WindowWidthStorage(); }
	uint32 Viewport::GetWindowHeight() { return WindowHeightStorage(); }

	float Viewport::GetBackbufferAspect()
	{
		const uint32 uHeight = BackbufferHeightStorage();
		if (uHeight == 0u)
		{
			return 1.0f;
		}
		return static_cast<float>(BackbufferWidthStorage()) / static_cast<float>(uHeight);
	}
}
