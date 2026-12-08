#pragma once

#include <cstdint>

#include "Core/Core.h"
#include "Core/Templates/ArrayList.h"
#include "Renderer/UI/DrawList.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// WidgetCommandBuffer
	// -------------------------------------------------------------------------
	// The IMMEDIATE-MODE half of the UI: a caller pushes what it wants drawn
	// this frame (a rect, a text run, a textured quad, a clip rectangle) in the
	// order it wants it painted, with no retained state of its own. AppendTo()
	// flattens the buffer into the frame's DrawList, interleaved with whatever
	// the retained layout tree produced - which is what lets an editor panel be
	// laid out by UILayout while a custom gizmo paints itself immediately.
	//
	// The buffer is bounded by the CONFIGURED limits (ui-native.yaml
	// widgetCommand section, read in the constructor: maxCommands /
	// textPoolBytes) and never allocates per push beyond its arrays' geometric
	// growth; a push that does not fit is reported once and dropped.
	//
	// The commands are the same POD type the draw list stores, so flattening is
	// a copy, not a translation - the two halves of the UI agree about what a
	// command means by construction.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList members: header-only templates.
	class RUNTIME_API WidgetCommandBuffer
	{
	public:
		static constexpr uint32 k_nInvalidTextOffset = 0xFFFFFFFFu;

		// Reads the buffer's bounds from Resource/ui-native.yaml.
		WidgetCommandBuffer();

		// Empties the buffer (capacity is kept).
		void Clear();

		// -------- Push --------
		void PushRect(const UiRect& rect, const UiColor& color, float fCornerRadius = 0.0f);

		// Copies the UTF-8 bytes into the buffer's text pool and pushes a Text
		// command. Returns false when the argument is empty or a bound is
		// reached.
		bool PushText(
			uint32 uFontHandle,
			const UiRect& rect,
			const UiColor& color,
			const char* pTextUtf8,
			uint32 uTextByteCount);

		void PushTexture(
			uint32 uTextureId,
			const UiRect& rect,
			const UiColor& tintColor,
			float fTexCoordU0 = 0.0f,
			float fTexCoordV0 = 0.0f,
			float fTexCoordU1 = 1.0f,
			float fTexCoordV1 = 1.0f);

		// Intersects the current clip with clipRect; PopClipRect removes it.
		void PushClipRect(const UiRect& clipRect);
		void PopClipRect();

		// -------- Flatten --------
		// Appends every pushed command to the draw list, in order, copying the
		// text runs from this buffer's pool into the draw list's pool.
		uint32 AppendTo(DrawList& outDrawList) const;

		// -------- Observers --------
		uint32 GetCommandCount() const { return static_cast<uint32>(m_Commands.GetSize()); }
		uint32 GetClipDepth() const { return m_uClipDepth; }
		uint32 GetDroppedCommandCount() const { return m_uDroppedCommandCount; }
		bool IsEmpty() const { return m_Commands.IsEmpty(); }

		const ArrayList<UiDrawCommand>& GetCommands() const { return m_Commands; }
		const ArrayList<char>& GetTextPool() const { return m_TextPool; }

	private:
		// Appends a command with the given type and returns it, or nullptr when
		// the buffer reached its configured command limit (reported once).
		UiDrawCommand* AddCommand(UiDrawCommandType eType);

		uint32 AppendText(const char* pTextUtf8, uint32 uTextByteCount);

		ArrayList<UiDrawCommand> m_Commands;
		ArrayList<char> m_TextPool;

		// Bounds read from ui-native.yaml in the constructor.
		uint32 m_uMaxCommandCount = 0;
		uint32 m_uMaxTextPoolByteSize = 0;

		uint32 m_uClipDepth = 0;
		uint32 m_uDroppedCommandCount = 0;
		bool m_bHasReportedCommandOverflow = false;
		bool m_bHasReportedTextPoolOverflow = false;
	};
#pragma warning(pop)
}
