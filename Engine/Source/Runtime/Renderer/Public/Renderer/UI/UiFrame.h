#pragma once

#include <cstdint>

#include "Core/Core.h"
#include "Renderer/UI/DrawList.h"
#include "Renderer/UI/UILayout.h"
#include "Renderer/UI/WidgetCommand.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Pointer input -> UI events
	// -------------------------------------------------------------------------
	// The frame receives pointer input from the platform layer (Core/Input) and
	// turns it into SEMANTIC UI events: which widget the pointer is over, which
	// one it pressed, which one it clicked. That routing is the part of a UI the
	// engine can do for every caller; what a click DOES stays with the caller.
	// -------------------------------------------------------------------------
	enum class UiPointerEventType : uint32
	{
		Move = 0,
		Down = 1,
		Up = 2,
	};

	enum class UiEventType : uint32
	{
		PointerEnter = 0,
		PointerLeave = 1,
		PointerDown = 2,
		PointerUp = 3,
		Click = 4,
		PointerMove = 5,
	};

	// One routable UI event, POD. hWidget is the widget the event is about
	// (k_nInvalidLayoutHandle when the pointer is over no widget).
	struct UiEvent
	{
		UiEventType eType = UiEventType::PointerMove;
		uint32 uButton = 0;
		LayoutHandle hWidget = k_nInvalidLayoutHandle;
		float fX = 0.0f;
		float fY = 0.0f;
	};

	// One raw pointer sample queued before a frame is submitted.
	struct UiPointerEvent
	{
		UiPointerEventType eType = UiPointerEventType::Move;
		uint32 uButton = 0;
		float fX = 0.0f;
		float fY = 0.0f;
	};

	// -------------------------------------------------------------------------
	// UiFrame
	// -------------------------------------------------------------------------
	// One frame of the native UI. It is the place where the two ways to describe
	// an interface meet:
	//
	//   * the RETAINED layout tree (UILayout) is measured, arranged and painted
	//     into the frame's DrawList, and
	//   * the IMMEDIATE-MODE commands (WidgetCommandBuffer) are appended after it
	//     in push order.
	//
	// A frame is: BeginFrame(width, height) -> [layout property updates and
	// layout tree drawing happen through UILayout; immediate commands are pushed
	// into GetCommandBuffer(); pointer input is queued with PushPointerEvent()]
	// -> SubmitFrame(). SubmitFrame() is the only point that touches the layout,
	// so a caller cannot observe half a frame.
	//
	// The frame OWNS the DrawList SubmitFrame() produces (GetDrawList()) and the
	// semantic events it routed (PopEvent()); both stay valid until the next
	// BeginFrame. Single-threaded: the frame thread drives it.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList members: header-only templates.
	class RUNTIME_API UiFrame
	{
	public:
		// The event-queue sizes are configuration (ui-native.yaml frame section,
		// read in the constructor: maxQueuedPointerEvents / maxQueuedEvents).

		// The process-wide UI frame (owned by Core/EngineServices.h).
		static UiFrame& Get();

		// Prepares the frame for the given extent (pixels). Clears the previous
		// frame's draw list, immediate commands and events.
		bool BeginFrame(float fWidth, float fHeight);

		// Lays out the retained tree, appends the immediate commands, routes the
		// queued pointer input and publishes the DrawList. Returns false when no
		// frame was open.
		bool SubmitFrame();

		bool IsFrameOpen() const;
		bool IsFrameReady() const;
		float GetFrameWidth() const;
		float GetFrameHeight() const;
		uint32 GetSubmittedFrameCount() const;

		// The draw list of the last submitted frame.
		const DrawList& GetDrawList() const;

		// The immediate-mode command buffer of the frame being built.
		WidgetCommandBuffer& GetCommandBuffer();

		// -------- Input --------
		// Queues one pointer sample for the next SubmitFrame(). Returns false
		// when the queue is full.
		bool PushPointerEvent(UiPointerEventType eType, float fX, float fY, uint32 uButton = 0);

		// Pops the oldest routed event; false when none is left.
		bool PopEvent(UiEvent& outEvent);

		uint32 GetPendingEventCount() const;

		// The widget the pointer was last over / last pressed (valid handles or
		// k_nInvalidLayoutHandle), for callers that draw hover/pressed states.
		LayoutHandle GetHoveredWidget() const;
		LayoutHandle GetPressedWidget() const;

		// The layout tree the frame paints (the process-wide one).
		UILayout& GetLayout();

		// Whether SubmitFrame paints the retained layout tree into the draw list
		// (default true). A pure immediate-mode caller turns it off.
		void SetBuildLayoutDrawList(bool bIsEnabled);

	private:
		// The registry in Core/EngineServices.h owns this service's storage and
		// lifetime, so it has to be able to construct and destroy it.
		friend class EngineServices;

		UiFrame();
		~UiFrame();

		UiFrame(const UiFrame&) = delete;
		UiFrame& operator=(const UiFrame&) = delete;

		// Routes one queued pointer sample through the layout tree and appends
		// the resulting semantic events.
		void RoutePointerEvent(const UiPointerEvent& pointerEvent);

		// Appends one semantic event, dropping the oldest when the queue is full
		// (the newest input is what the user is doing).
		void EmitEvent(const UiEvent& uiEvent);

		struct Impl;
		Impl* m_pImpl = nullptr;
	};
#pragma warning(pop)
}
