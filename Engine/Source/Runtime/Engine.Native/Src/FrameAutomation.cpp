#include "Core/RuntimePCH.h"
#include "Engine.Native/FrameAutomation.h"

#include <algorithm>

#include "Core/Input/InputManager.h"
#include "Core/Logging/Log.h"
#include "Core/PlatformMisc.h"
#include "Core/Time.h"
#include "Resource/Scene/Scene.h"
#include "RHI/IGraphics.h"
#include "ScriptBackend/ScriptHost.h"
#include "ScriptBackend/ScriptTypes.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "FrameAutomation";

	FrameAutomation::FrameAutomation(ApplicationArguments& config)
		: m_Config(config)
	{
		// Preserve argument order for multiple captures of the same frame.
		auto& captures = config.FrameCaptures;
		if (captures.GetSize() > 1)
			std::stable_sort(captures.GetData(), captures.GetData() + captures.GetSize(),
				[](const auto& a, const auto& b) { return a.uFrameIndex < b.uFrameIndex; });
	}

	bool FrameAutomation::HasPendingInput() const
	{
		return m_PendingKey || m_NextKey < m_Config.KeySimulationSteps.GetSize() ||
			m_NextMouse < m_Config.MouseSimulationSteps.GetSize() ||
			m_NextResize < m_Config.ResizeSimulationSteps.GetSize();
	}

	void FrameAutomation::PostInput(void* window)
	{
		const auto now = static_cast<uint32>(Time::Get().GetUnscaledElapsedTime() * 1000.0f);
		const auto& keys = m_Config.KeySimulationSteps;
		while (m_NextKey < keys.GetSize() && keys[m_NextKey].uStartMilliseconds <= now)
		{
			const auto& step = keys[m_NextKey++];
			LOG_INFO(kLogTag, "Simulating key down 0x{:X} at {} ms.", step.uVirtualKeyCode, now);
			PlatformMisc::PostWindowKeyMessage(window, step.uVirtualKeyCode, true);
			if (step.uHoldMilliseconds == 0)
				PlatformMisc::PostWindowKeyMessage(window, step.uVirtualKeyCode, false);
			else
			{
				m_PendingKey = step.uVirtualKeyCode;
				m_ReleaseTime = now + step.uHoldMilliseconds;
			}
		}
		if (m_PendingKey && now >= m_ReleaseTime)
		{
			LOG_INFO(kLogTag, "Simulating key up 0x{:X} at {} ms.", m_PendingKey, now);
			PlatformMisc::PostWindowKeyMessage(window, m_PendingKey, false);
			m_PendingKey = 0;
		}

		const auto& mouse = m_Config.MouseSimulationSteps;
		while (m_NextMouse < mouse.GetSize() && mouse[m_NextMouse].uStartMilliseconds <= now)
		{
			// The first scripted position establishes the origin for mouse deltas.
			if (m_NextMouse == 0)
				InputManager::Get().ForgetMousePosition();
			const auto& step = mouse[m_NextMouse++];
			LOG_INFO(kLogTag, "Simulating mouse move to ({}, {}) at {} ms.", step.nClientX, step.nClientY, now);
			InputManager::Get().ExpectScriptedMousePosition(step.nClientX, step.nClientY);
			PlatformMisc::PostWindowMouseMoveMessage(window, step.nClientX, step.nClientY);
		}

		const auto& sizes = m_Config.ResizeSimulationSteps;
		while (m_NextResize < sizes.GetSize() && sizes[m_NextResize].uStartMilliseconds <= now)
		{
			const auto& step = sizes[m_NextResize++];
			LOG_INFO(kLogTag, "Resizing the window to {}x{} at {} ms.", step.uClientWidth, step.uClientHeight, now);
			PlatformMisc::ResizeWindow(window, step.uClientWidth, step.uClientHeight);
		}
	}

	void FrameAutomation::Capture(uint32 frameIndex, IGraphics& renderer)
	{
		const auto& captures = m_Config.FrameCaptures;
		while (m_NextCapture < captures.GetSize() && captures[m_NextCapture].uFrameIndex == frameIndex)
		{
			const auto& path = captures[m_NextCapture++].sFilePath;
			auto& scene = Scene::Get();
			const auto object = ScriptHost::Get().GetPrimaryScriptGameObjectHandle();
			const auto* transform = scene.FindTransform(scene.FindGameObjectTransformHandle(object));
			float x = 0, y = 0, z = 0;
			if (transform)
				transform->GetLocalPosition(x, y, z);

			LOG_INFO(kLogTag, "Capture at frame {}: script position={:p}, deltaTime={}, elapsed={} ms.",
				frameIndex, Position2D{ x, y }, Time::Get().GetDeltaTime(),
				static_cast<uint32>(Time::Get().GetElapsedTime() * 1000.0f));
			if (renderer.CaptureFramebuffer(path))
				LOG_INFO(kLogTag, "Framebuffer captured to {}", path.GetData());
			else
				LOG_ERROR(kLogTag, "Framebuffer capture failed.");
		}
	}
}
