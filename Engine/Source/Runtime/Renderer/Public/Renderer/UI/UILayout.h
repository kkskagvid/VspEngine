#pragma once

#include <cstdint>

#include "Core/Core.h"
#include "Renderer/UI/DrawList.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// LayoutHandle
	// -------------------------------------------------------------------------
	// A handle to one widget of the retained tree: (generation << 32) |
	// (slot index + 1). The generation is what makes a destroyed widget's handle
	// invalid FOREVER: a later widget that reuses the slot gets a new generation,
	// so a stale handle can never address it. 0 is never a valid handle.
	// -------------------------------------------------------------------------
	using LayoutHandle = uint64;

	static constexpr LayoutHandle k_nInvalidLayoutHandle = 0;

	// What a widget IS. The type decides how it paints and what it measures
	// itself against (a Label measures its text, a Panel its children).
	enum class UiWidgetType : uint32
	{
		Panel = 0,
		Label = 1,
		Image = 2,
		Button = 3,
	};

	// How a container places its children.
	enum class UiLayoutDirection : uint32
	{
		Vertical = 0,
		Horizontal = 1,
		Overlay = 2,
	};

	// How one axis of a widget gets its size.
	enum class UiSizeMode : uint32
	{
		// Fit the content: children for a container, the measured text for a
		// label.
		Auto = 0,

		// Exactly UiPropertyId::WidthValue / HeightValue pixels.
		Fixed = 1,

		// A FRACTION (0..1) of the parent's content extent on that axis.
		Percent = 2,
	};

	// One settable widget property. The property updates are queued by
	// SetProperty*() and applied by ApplyUpdates() (the "property update
	// batch"), so a caller that changes ten widgets pays one relayout.
	enum class UiPropertyId : uint32
	{
		Visible = 0,        // int (0/1)
		WidthMode = 1,      // int (UiSizeMode)
		WidthValue = 2,     // float (pixels or a 0..1 fraction)
		HeightMode = 3,     // int (UiSizeMode)
		HeightValue = 4,    // float (pixels or a 0..1 fraction)
		PaddingLeft = 5,    // float
		PaddingTop = 6,     // float
		PaddingRight = 7,   // float
		PaddingBottom = 8,  // float
		Spacing = 9,        // float, between children of a container
		Direction = 10,     // int (UiLayoutDirection)
		Color = 11,         // UiColor (rect tint / text colour)
		CornerRadius = 12,  // float
		FontHandle = 13,    // int (UI/TextSystem.h handle; 0 = no text)
		TextureId = 14,     // int (caller's texture id for an Image)
		Text = 15,          // offset+length in the layout's character pool
	};

	// -------------------------------------------------------------------------
	// UILayout
	// -------------------------------------------------------------------------
	// The retained side of the native UI: a tree of widgets that survives frames.
	// A frame
	//   1. writes the properties that changed into the update batch
	//      (SetProperty*),
	//   2. flushes them (ApplyUpdates),
	//   3. measures and arranges the tree against the frame's extent
	//      (Measure/Arrange, or Layout in one call),
	//   4. appends the tree's paint commands to the frame's DrawList
	//      (AppendToDrawList).
	//
	// The layout rule is deliberately small and deterministic:
	//   * every widget is a box with padding and a content area;
	//   * a container stacks its children vertically/horizontally (or overlays
	//     them) inside its content area, separated by Spacing;
	//   * a child's width/height is Auto (its own content), Fixed (pixels) or
	//     Percent (a fraction of the parent's content extent);
	//   * a Label's Auto size is its measured text, a Panel's is its children.
	// There is no alignment, wrapping or constraint solving: what an editor
	// panel needs, and nothing a caller has to guess about.
	//
	// Text lives in the layout's own UTF-8 CHARACTER POOL: AppendText returns an
	// offset, and the Text property is that offset plus a length. The pool never
	// moves text, and offsets stay valid until Clear(), so the C ABI can hand
	// managed code an offset instead of marshalling a string per call.
	//
	// Single-threaded: the frame thread owns the tree (like every other engine
	// service). Nothing throws; invalid handles are reported through the return
	// value and ignored.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList members: header-only templates.
	class RUNTIME_API UILayout
	{
	public:
		// The character pool's capacity and the default widget metrics/limits are
		// read from Resource/ui-native.yaml in the constructor (layout section):
		// padding/spacing/size defaults, maxWidgetCount and textPoolBytes are a
		// project's own UI policy, not engine truth.
		static constexpr uint32 k_nInvalidTextOffset = 0xFFFFFFFFu;

		// The process-wide layout (owned by Core/EngineServices.h).
		static UILayout& Get();

		// -------- Character pool --------
		// Copies UTF-8 bytes (plus a NUL) into the layout's pool and returns the
		// offset; k_nInvalidTextOffset when the buffer is null/empty or the pool
		// is full.
		uint32 AppendText(const char* pTextUtf8, uint32 uTextByteCount);

		// -------- Tree --------
		// Creates a widget as the last child of hParent (k_nInvalidLayoutHandle
		// creates the ROOT; there is exactly one). Returns
		// k_nInvalidLayoutHandle on failure (reported in the log).
		LayoutHandle CreateWidget(LayoutHandle hParent, UiWidgetType eType);

		// Destroys a widget and its whole subtree.
		bool DestroyWidget(LayoutHandle hWidget);

		// Destroys every widget and clears the character pool.
		void Clear();

		LayoutHandle GetRoot() const;
		bool IsWidgetValid(LayoutHandle hWidget) const;
		UiWidgetType GetWidgetType(LayoutHandle hWidget) const;
		uint32 GetWidgetCount() const;

		// The handle of the uWidgetIndex-th live widget (slot order), or
		// k_nInvalidLayoutHandle past the end.
		LayoutHandle GetWidgetAt(uint32 uWidgetIndex) const;

		// -------- Property batch --------
		// Queue one property update. The widget is validated when the batch is
		// applied, not here, so an update on a destroyed widget is simply
		// dropped.
		bool SetPropertyFloat(LayoutHandle hWidget, UiPropertyId eProperty, float fValue);
		bool SetPropertyInt(LayoutHandle hWidget, UiPropertyId eProperty, int32 nValue);
		bool SetPropertyColor(LayoutHandle hWidget, const UiColor& color);
		bool SetPropertyText(LayoutHandle hWidget, uint32 uTextOffset, uint32 uTextLength);

		// Applies every queued update and marks the layout dirty. Returns the
		// number of updates applied. Layout() calls it first, so a caller that
		// forgets it still gets the frame it described.
		uint32 ApplyUpdates();

		bool HasPendingUpdates() const;
		uint32 GetPendingUpdateCount() const;

		// -------- Measure / arrange --------
		// Measures the whole tree against the extent it has to fit (the frame
		// size). Cheap enough to call every frame; the result is cached per
		// Arrange until the next update.
		void Measure(float fAvailableWidth, float fAvailableHeight);

		// Arranges the measured tree into frameRect (the frame's pixel space).
		void Arrange(const UiRect& frameRect);

		// ApplyUpdates + Measure(fWidth, fHeight) + Arrange({0,0,fWidth,fHeight}).
		void Layout(float fWidth, float fHeight);

		// -------- Queries --------
		// The arranged bounds of a widget (zeroes for an invalid handle). Valid
		// after Arrange/Layout.
		bool GetBounds(LayoutHandle hWidget, UiRect& outBounds) const;

		// The deepest visible widget containing the point, or
		// k_nInvalidLayoutHandle. Used for hover/press/click routing.
		LayoutHandle HitTest(float fPointX, float fPointY) const;

		// -------- Paint --------
		// Appends the tree's commands to the draw list in paint order: a widget
		// paints itself, then its children.
		uint32 AppendToDrawList(DrawList& outDrawList) const;

		// The NUL-terminated text a pool offset addresses, or nullptr.
		const char* GetTextAtOffset(uint32 uTextOffset) const;

	private:
		// The registry in Core/EngineServices.h owns this service's storage and
		// lifetime, so it has to be able to construct and destroy it.
		friend class EngineServices;

		UILayout();
		~UILayout();

		UILayout(const UILayout&) = delete;
		UILayout& operator=(const UILayout&) = delete;

		struct Impl;
		Impl* m_pImpl = nullptr;
	};
#pragma warning(pop)
}
