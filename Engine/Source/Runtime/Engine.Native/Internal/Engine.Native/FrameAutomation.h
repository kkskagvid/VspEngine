#pragma once

#include "Core/Application.h"

namespace Vsp
{
	class IGraphics;

	// The runtime owns the schedules for the entire run.
	class FrameAutomation
	{
	public:
		explicit FrameAutomation(ApplicationArguments& config);
		bool HasPendingInput() const;
		void PostInput(void* window);
		void Capture(uint32 frameIndex, IGraphics& renderer);

	private:
		const ApplicationArguments& m_Config;
		size_t m_NextKey = 0;
		size_t m_NextMouse = 0;
		size_t m_NextResize = 0;
		size_t m_NextCapture = 0;
		uint32 m_PendingKey = 0;
		uint32 m_ReleaseTime = 0;
	};
}
