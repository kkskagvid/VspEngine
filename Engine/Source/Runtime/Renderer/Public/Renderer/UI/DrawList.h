#pragma once

#include <cstdint>

#include "Core/Core.h"
#include "Core/Templates/ArrayList.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// UiRect / UiColor
	// -------------------------------------------------------------------------
	// The two value types every UI command is made of. Both are POD and use the
	// UI space the whole module works in: pixels, +X right, +Y DOWN, origin at
	// the frame's top-left corner (what a layout arranges in and a renderer
	// draws in).
	// -------------------------------------------------------------------------
	struct UiRect
	{
		float fX = 0.0f;
		float fY = 0.0f;
		float fWidth = 0.0f;
		float fHeight = 0.0f;

		float GetRight() const { return fX + fWidth; }
		float GetBottom() const { return fY + fHeight; }

		bool IsEmpty() const { return fWidth <= 0.0f || fHeight <= 0.0f; }

		bool Contains(float fPointX, float fPointY) const
		{
			return fPointX >= fX && fPointX < (fX + fWidth) && fPointY >= fY && fPointY < (fY + fHeight);
		}

		// The part of this rectangle that is also inside other. An empty result
		// has a non-positive width/height.
		UiRect Intersect(const UiRect& other) const
		{
			const float fLeft = (fX > other.fX) ? fX : other.fX;
			const float fTop = (fY > other.fY) ? fY : other.fY;
			const float fRight = (GetRight() < other.GetRight()) ? GetRight() : other.GetRight();
			const float fBottom = (GetBottom() < other.GetBottom()) ? GetBottom() : other.GetBottom();

			UiRect result;
			result.fX = fLeft;
			result.fY = fTop;
			result.fWidth = (fRight > fLeft) ? (fRight - fLeft) : 0.0f;
			result.fHeight = (fBottom > fTop) ? (fBottom - fTop) : 0.0f;
			return result;
		}
	};

	struct UiColor
	{
		float fRed = 1.0f;
		float fGreen = 1.0f;
		float fBlue = 1.0f;
		float fAlpha = 1.0f;
	};

	// -------------------------------------------------------------------------
	// UiDrawCommandType
	// -------------------------------------------------------------------------
	// What one recorded command draws (or changes):
	//   Rect    - a filled (optionally rounded) rectangle in UiRect, coloured
	//             with UiColor. The primitive every panel/background is.
	//   Text    - a UTF-8 run addressed by offset+length in the draw list's text
	//             pool, laid out inside UiRect at uAuxiliary's font. The
	//             renderer expands it into glyph quads (UI/TextSystem.h).
	//   Texture - a textured quad in UiRect; uAuxiliary is the caller's texture
	//             id and uAuxiliary2/3 + fTexCoord[2..3] address the sub-rect.
	//   ClipPush/ClipPop - push/intersect the scissor rectangle; draws between
	//             them are clipped to it.
	// -------------------------------------------------------------------------
	enum class UiDrawCommandType : uint32
	{
		Rect = 0,
		Text = 1,
		Texture = 2,
		ClipPush = 3,
		ClipPop = 4,
	};

	// One vertex of the UI vertex stream: screen-space position, texture
	// coordinates and a colour. 32 bytes, floats only, so a backend can upload
	// it without conversion.
	struct UiVertex
	{
		float fPositionX = 0.0f;
		float fPositionY = 0.0f;
		float fTexCoordU = 0.0f;
		float fTexCoordV = 0.0f;
		float fColorRed = 1.0f;
		float fColorGreen = 1.0f;
		float fColorBlue = 1.0f;
		float fColorAlpha = 1.0f;
	};

	static constexpr uint32 k_nUiVertexByteSize = 32;

	// -------------------------------------------------------------------------
	// UiDrawCommand
	// -------------------------------------------------------------------------
	// One recorded UI command. A tagged value with a fixed, POD payload: the
	// draw list stores them contiguously and the renderer walks them with a
	// plain switch, so recording never allocates and playback never chases a
	// pointer.
	//
	// Text commands: uTextOffset/uTextLength address the draw list's text pool,
	// which holds the UTF-8 bytes followed by a NUL (so the offset can also be
	// handed to Font::MeasureText as a C string).
	// -------------------------------------------------------------------------
	struct UiDrawCommand
	{
		UiDrawCommandType eType = UiDrawCommandType::Rect;

		// Rect: 0. Text: the font handle. Texture: the caller's texture id.
		uint32 uAuxiliary = 0;

		UiRect Rect;
		UiColor Color;

		uint32 uTextOffset = 0;
		uint32 uTextLength = 0;

		// Corner radius of a Rect command (0 = a plain rectangle).
		float fCornerRadius = 0.0f;

		// Texture command: the normalized source rectangle inside the texture
		// (0,0)-(1,1) is a full-texture quad.
		float fTexCoordU0 = 0.0f;
		float fTexCoordV0 = 0.0f;
		float fTexCoordU1 = 1.0f;
		float fTexCoordV1 = 1.0f;
	};

	// -------------------------------------------------------------------------
	// UiTextRun
	// -------------------------------------------------------------------------
	// A text run as a caller describes it: which font, where, in what colour,
	// and which bytes of a text pool. DrawList::AddTextRun copies the bytes into
	// its own pool, so the caller's buffer may go away immediately.
	// -------------------------------------------------------------------------
	struct UiTextRun
	{
		uint32 uFontHandle = 0;
		uint32 uTextOffset = 0;
		uint32 uTextLength = 0;
		UiRect Rect;
		UiColor Color;
	};

	// -------------------------------------------------------------------------
	// DrawList
	// -------------------------------------------------------------------------
	// The UI's recorded output for one frame: an ordered list of POD commands
	// plus the UTF-8 text pool their offsets address. It is produced by the
	// layout tree and/or the immediate-mode command buffer (WidgetCommand.h) and
	// consumed by Render/UIRenderer, which turns it into vertices and RHI draw
	// commands.
	//
	// The list is bounded by the CONFIGURED limits (ui-native.yaml drawList
	// section, read in the constructor: maxCommands / textPoolBytes): exceeding a
	// bound is reported once and the command that did not fit is dropped, so a
	// runaway interface degrades instead of exhausting memory. The bounds are
	// runtime values because the amount of UI a project draws is its own policy.
	//
	// Single-threaded: one frame is built on the frame thread.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList members: header-only templates.
	class RUNTIME_API DrawList
	{
	public:
		// Reads the draw list's bounds from Resource/ui-native.yaml.
		DrawList();

		// Empties the command list and the text pool (capacity is kept).
		void Clear();

		// -------- Recording --------
		void PushClipRect(const UiRect& clipRect);
		void PopClipRect();

		void AddRect(const UiRect& rect, const UiColor& color, float fCornerRadius = 0.0f);

		// Copies the run's text into the pool and records a Text command.
		// Returns false when the command or the text did not fit.
		bool AddTextRun(const UiTextRun& textRun, const char* pTextUtf8, uint32 uTextByteCount);

		// Adds a textured quad. uTextureId is the caller's own texture
		// identifier; the renderer decides how to bind it.
		void AddTexture(
			const UiRect& rect,
			uint32 uTextureId,
			const UiColor& tintColor,
			float fTexCoordU0 = 0.0f,
			float fTexCoordV0 = 0.0f,
			float fTexCoordU1 = 1.0f,
			float fTexCoordV1 = 1.0f);

		// Appends UTF-8 bytes (plus a NUL terminator) to the text pool and
		// returns the offset; k_nInvalidUiTextOffset when the pool is full.
		uint32 AppendText(const char* pTextUtf8, uint32 uTextByteCount);

		static constexpr uint32 k_nInvalidUiTextOffset = 0xFFFFFFFFu;

		// -------- Observers --------
		uint32 GetCommandCount() const { return static_cast<uint32>(m_Commands.GetSize()); }
		uint32 GetTextPoolByteCount() const { return static_cast<uint32>(m_TextPool.GetSize()); }
		bool IsEmpty() const { return m_Commands.IsEmpty(); }

		// Clip stack depth after all recorded commands (a frame should end at 0).
		uint32 GetClipDepth() const { return m_uClipDepth; }

		// How many commands were dropped because a bound was reached.
		uint32 GetDroppedCommandCount() const { return m_uDroppedCommandCount; }

		const ArrayList<UiDrawCommand>& GetCommands() const { return m_Commands; }
		const ArrayList<char>& GetTextPool() const { return m_TextPool; }

	private:
		// Appends one command; nullptr once the configured command limit is
		// reached (reported once through the log), so the caller drops that
		// command.
		UiDrawCommand* AddCommand(UiDrawCommandType eType);

		void ReportDroppedCommand();

		ArrayList<UiDrawCommand> m_Commands;
		ArrayList<char> m_TextPool;

		// Bounds read from ui-native.yaml in the constructor.
		uint32 m_uMaxDrawCommandCount = 0;
		uint32 m_uMaxDrawTextPoolByteSize = 0;

		uint32 m_uClipDepth = 0;
		uint32 m_uDroppedCommandCount = 0;
		bool m_bHasReportedCommandOverflow = false;
		bool m_bHasReportedTextPoolOverflow = false;
	};
#pragma warning(pop)
}
