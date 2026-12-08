#include "Core/RuntimePCH.h"

#include <new>

#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/EngineServices.h"
#include "Core/Logging/Log.h"
#include "Renderer/UI/NativeUiSettings.h"
#include "Renderer/UI/UiFrame.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "UiFrame";

	// -------------------------------------------------------------------------
	// UiFrame::Impl
	// -------------------------------------------------------------------------
	struct UiFrame::Impl
	{
		DrawList FrameDrawList;
		WidgetCommandBuffer CommandBuffer;

		ArrayList<UiPointerEvent> PointerEvents;
		ArrayList<UiEvent> Events;

		float fWidth = 0.0f;
		float fHeight = 0.0f;
		bool bIsFrameOpen = false;
		bool bIsFrameReady = false;
		bool bBuildLayoutDrawList = true;
		uint32 uSubmittedFrameCount = 0;

		LayoutHandle hHovered = k_nInvalidLayoutHandle;
		LayoutHandle hPressed = k_nInvalidLayoutHandle;

		bool bHasReportedPointerQueueFull = false;
		bool bHasReportedEventQueueFull = false;

		// Queue bounds read from ui-native.yaml (frame section).
		uint32 uMaxQueuedPointerEventCount = 0;
		uint32 uMaxQueuedEventCount = 0;
	};

	// -------------------------------------------------------------------------
	// Lifetime
	// -------------------------------------------------------------------------

	UiFrame::UiFrame()
	{
		m_pImpl = new (std::nothrow) Impl();
		if (m_pImpl == nullptr)
		{
			LOG_ERROR(kLogTag, "The UI frame state could not be allocated; the UI frame is unusable.");
			return;
		}

		const NativeUiSettings& settings = GetNativeUiSettings();
		m_pImpl->uMaxQueuedPointerEventCount = settings.uMaxQueuedPointerEventCount;
		m_pImpl->uMaxQueuedEventCount = settings.uMaxQueuedEventCount;
	}

	UiFrame::~UiFrame()
	{
		delete m_pImpl;
		m_pImpl = nullptr;
	}

	UiFrame& UiFrame::Get()
	{
		// The registry owns this service: it is created on first use and destroyed
		// explicitly by EngineServices::ShutdownAll().
		return EngineServices::GetService<UiFrame>("UiFrame");
	}

	// -------------------------------------------------------------------------
	// Frame
	// -------------------------------------------------------------------------

	bool UiFrame::BeginFrame(float fWidth, float fHeight)
	{
		if (m_pImpl == nullptr)
		{
			return false;
		}

		Impl& impl = *m_pImpl;
		impl.FrameDrawList.Clear();
		impl.CommandBuffer.Clear();
		impl.PointerEvents.Clear();
		impl.Events.Clear();
		impl.fWidth = (fWidth > 0.0f) ? fWidth : 0.0f;
		impl.fHeight = (fHeight > 0.0f) ? fHeight : 0.0f;
		impl.bIsFrameOpen = true;
		impl.bIsFrameReady = false;
		return true;
	}

	bool UiFrame::SubmitFrame()
	{
		if (m_pImpl == nullptr || !m_pImpl->bIsFrameOpen)
		{
			LOG_WARNING(kLogTag, "SubmitFrame was called without an open frame; the frame is dropped.");
			return false;
		}

		Impl& impl = *m_pImpl;

		// 1. The retained half: flush the property batch, then measure and
		//    arrange the tree against this frame's extent.
		UILayout& layout = UILayout::Get();
		layout.ApplyUpdates();
		layout.Measure(impl.fWidth, impl.fHeight);

		UiRect frameRect;
		frameRect.fX = 0.0f;
		frameRect.fY = 0.0f;
		frameRect.fWidth = impl.fWidth;
		frameRect.fHeight = impl.fHeight;
		layout.Arrange(frameRect);

		// 2. The draw list: the layout tree first, then the immediate commands on
		//    top, in the order they were pushed.
		impl.FrameDrawList.Clear();
		if (impl.bBuildLayoutDrawList)
		{
			layout.AppendToDrawList(impl.FrameDrawList);
		}
		impl.CommandBuffer.AppendTo(impl.FrameDrawList);

		// A frame must end with a balanced clip stack, otherwise the renderer
		// would inherit a scissor nothing closes. Close what is still open.
		while (impl.FrameDrawList.GetClipDepth() > 0)
		{
			impl.FrameDrawList.PopClipRect();
		}

		// 3. Route the pointer input that arrived during the frame through the
		//    tree that was just arranged.
		for (size_t nPointerEventIndex = 0; nPointerEventIndex < impl.PointerEvents.GetSize(); ++nPointerEventIndex)
		{
			RoutePointerEvent(impl.PointerEvents[nPointerEventIndex]);
		}
		impl.PointerEvents.Clear();

		impl.bIsFrameOpen = false;
		impl.bIsFrameReady = true;
		++impl.uSubmittedFrameCount;
		return true;
	}

	bool UiFrame::IsFrameOpen() const
	{
		return (m_pImpl != nullptr) && m_pImpl->bIsFrameOpen;
	}

	bool UiFrame::IsFrameReady() const
	{
		return (m_pImpl != nullptr) && m_pImpl->bIsFrameReady;
	}

	float UiFrame::GetFrameWidth() const
	{
		return (m_pImpl != nullptr) ? m_pImpl->fWidth : 0.0f;
	}

	float UiFrame::GetFrameHeight() const
	{
		return (m_pImpl != nullptr) ? m_pImpl->fHeight : 0.0f;
	}

	uint32 UiFrame::GetSubmittedFrameCount() const
	{
		return (m_pImpl != nullptr) ? m_pImpl->uSubmittedFrameCount : 0;
	}

	const DrawList& UiFrame::GetDrawList() const
	{
		if (m_pImpl == nullptr)
		{
			// A reference has to refer to something: the empty list a caller that
			// forgot to initialize sees is the same answer as a frame with nothing
			// in it.
			static const DrawList s_EmptyDrawList;
			return s_EmptyDrawList;
		}
		return m_pImpl->FrameDrawList;
	}

	WidgetCommandBuffer& UiFrame::GetCommandBuffer()
	{
		// The frame is created on first use, so a caller pushing into the buffer
		// before BeginFrame still has a buffer (the push is discarded by the next
		// BeginFrame). If the state could not be allocated, pushes go to a static
		// buffer instead of dereferencing null.
		if (m_pImpl == nullptr)
		{
			static WidgetCommandBuffer s_FallbackCommandBuffer;
			return s_FallbackCommandBuffer;
		}
		return m_pImpl->CommandBuffer;
	}

	// -------------------------------------------------------------------------
	// Input routing
	// -------------------------------------------------------------------------

	bool UiFrame::PushPointerEvent(UiPointerEventType eType, float fX, float fY, uint32 uButton)
	{
		if (m_pImpl == nullptr)
		{
			return false;
		}

		Impl& impl = *m_pImpl;
		if (impl.PointerEvents.GetSize() >= impl.uMaxQueuedPointerEventCount)
		{
			if (!impl.bHasReportedPointerQueueFull)
			{
				impl.bHasReportedPointerQueueFull = true;
				LOG_WARNING(kLogTag, "The pointer event queue is full ({} event(s)); further input is dropped.",
					impl.uMaxQueuedPointerEventCount);
			}
			return false;
		}

		UiPointerEvent pointerEvent;
		pointerEvent.eType = eType;
		pointerEvent.uButton = uButton;
		pointerEvent.fX = fX;
		pointerEvent.fY = fY;
		impl.PointerEvents.Add(pointerEvent);
		return true;
	}

	void UiFrame::RoutePointerEvent(const UiPointerEvent& pointerEvent)
	{
		Impl& impl = *m_pImpl;
		UILayout& layout = UILayout::Get();
		const LayoutHandle hHitWidget = layout.HitTest(pointerEvent.fX, pointerEvent.fY);

		UiEvent uiEvent;
		uiEvent.hWidget = hHitWidget;
		uiEvent.fX = pointerEvent.fX;
		uiEvent.fY = pointerEvent.fY;
		uiEvent.uButton = pointerEvent.uButton;

		switch (pointerEvent.eType)
		{
		case UiPointerEventType::Move:
			if (hHitWidget != impl.hHovered)
			{
				if (impl.hHovered != k_nInvalidLayoutHandle)
				{
					UiEvent leaveEvent = uiEvent;
					leaveEvent.eType = UiEventType::PointerLeave;
					leaveEvent.hWidget = impl.hHovered;
					EmitEvent(leaveEvent);
				}
				if (hHitWidget != k_nInvalidLayoutHandle)
				{
					UiEvent enterEvent = uiEvent;
					enterEvent.eType = UiEventType::PointerEnter;
					EmitEvent(enterEvent);
				}
				impl.hHovered = hHitWidget;
			}
			uiEvent.eType = UiEventType::PointerMove;
			EmitEvent(uiEvent);
			break;

		case UiPointerEventType::Down:
			impl.hPressed = hHitWidget;
			uiEvent.eType = UiEventType::PointerDown;
			EmitEvent(uiEvent);
			break;

		case UiPointerEventType::Up:
		{
			uiEvent.eType = UiEventType::PointerUp;
			EmitEvent(uiEvent);

			// A click is a release over the widget that received the press: the
			// press/release pair is what makes a click, not the release alone.
			if (impl.hPressed != k_nInvalidLayoutHandle && impl.hPressed == hHitWidget)
			{
				UiEvent clickEvent = uiEvent;
				clickEvent.eType = UiEventType::Click;
				EmitEvent(clickEvent);
			}
			impl.hPressed = k_nInvalidLayoutHandle;
			break;
		}

		default:
			break;
		}
	}

	void UiFrame::EmitEvent(const UiEvent& uiEvent)
	{
		Impl& impl = *m_pImpl;
		if (impl.Events.GetSize() >= impl.uMaxQueuedEventCount)
		{
			// Keep the newest: an event the caller did not pop in time is stale
			// input, and the one just routed is what the user is doing.
			impl.Events.RemoveAt(0);
			if (!impl.bHasReportedEventQueueFull)
			{
				impl.bHasReportedEventQueueFull = true;
				LOG_WARNING(kLogTag, "The routed event queue is full ({} event(s)); the oldest event was dropped.",
					impl.uMaxQueuedEventCount);
			}
		}
		impl.Events.Add(uiEvent);
	}

	bool UiFrame::PopEvent(UiEvent& outEvent)
	{
		if (m_pImpl == nullptr || m_pImpl->Events.IsEmpty())
		{
			return false;
		}
		outEvent = m_pImpl->Events[0];
		m_pImpl->Events.RemoveAt(0);
		return true;
	}

	uint32 UiFrame::GetPendingEventCount() const
	{
		return (m_pImpl != nullptr) ? static_cast<uint32>(m_pImpl->Events.GetSize()) : 0;
	}

	LayoutHandle UiFrame::GetHoveredWidget() const
	{
		return (m_pImpl != nullptr) ? m_pImpl->hHovered : k_nInvalidLayoutHandle;
	}

	LayoutHandle UiFrame::GetPressedWidget() const
	{
		return (m_pImpl != nullptr) ? m_pImpl->hPressed : k_nInvalidLayoutHandle;
	}

	UILayout& UiFrame::GetLayout()
	{
		return UILayout::Get();
	}

	void UiFrame::SetBuildLayoutDrawList(bool bIsEnabled)
	{
		if (m_pImpl != nullptr)
		{
			m_pImpl->bBuildLayoutDrawList = bIsEnabled;
		}
	}
}
