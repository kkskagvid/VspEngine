#include "Core/RuntimePCH.h"

#include <cstring>

#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/Logging/Log.h"
#include "Renderer/UI/DrawList.h"
#include "Renderer/UI/NativeUiSettings.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "DrawList";

	DrawList::DrawList()
	{
		const NativeUiSettings& settings = GetNativeUiSettings();
		m_uMaxDrawCommandCount = settings.uDrawListMaxCommandCount;
		m_uMaxDrawTextPoolByteSize = settings.uDrawListTextPoolByteCount;
	}

	void DrawList::Clear()
	{
		m_Commands.Clear();
		m_TextPool.Clear();
		m_uClipDepth = 0;
		m_uDroppedCommandCount = 0;
	}

	UiDrawCommand* DrawList::AddCommand(UiDrawCommandType eType)
	{
		if (m_Commands.GetSize() >= m_uMaxDrawCommandCount)
		{
			ReportDroppedCommand();
			return nullptr;
		}

		UiDrawCommand command;
		command.eType = eType;
		UiDrawCommand& added = m_Commands.Add(command);
		return &added;
	}

	void DrawList::ReportDroppedCommand()
	{
		if (!m_bHasReportedCommandOverflow)
		{
			m_bHasReportedCommandOverflow = true;
			LOG_WARNING(kLogTag,
				"The draw list reached its {} command limit; further commands are dropped for this frame.",
				m_uMaxDrawCommandCount);
		}
		++m_uDroppedCommandCount;
	}

	uint32 DrawList::AppendText(const char* pTextUtf8, uint32 uTextByteCount)
	{
		if (pTextUtf8 == nullptr || uTextByteCount == 0)
		{
			return k_nInvalidUiTextOffset;
		}

		// The pool stores the bytes plus a NUL, so a command's offset is usable
		// as a C string by the font shaper without copying again.
		const size_t nRequiredByteCount = static_cast<size_t>(uTextByteCount) + 1u;
		const size_t nPoolByteCount = static_cast<size_t>(m_TextPool.GetSize());
		if (nPoolByteCount + nRequiredByteCount > m_uMaxDrawTextPoolByteSize)
		{
			if (!m_bHasReportedTextPoolOverflow)
			{
				m_bHasReportedTextPoolOverflow = true;
				LOG_WARNING(kLogTag,
					"The draw list text pool reached its {} byte limit; further text is dropped for this frame.",
					m_uMaxDrawTextPoolByteSize);
			}
			return k_nInvalidUiTextOffset;
		}

		const uint32 uOffset = static_cast<uint32>(nPoolByteCount);
		m_TextPool.Reserve(nPoolByteCount + nRequiredByteCount);
		for (uint32 uByteIndex = 0; uByteIndex < uTextByteCount; ++uByteIndex)
		{
			m_TextPool.Add(pTextUtf8[uByteIndex]);
		}
		m_TextPool.Add('\0');
		return uOffset;
	}

	void DrawList::PushClipRect(const UiRect& clipRect)
	{
		UiDrawCommand* pCommand = AddCommand(UiDrawCommandType::ClipPush);
		if (pCommand == nullptr)
		{
			return;
		}
		pCommand->Rect = clipRect;
		++m_uClipDepth;
	}

	void DrawList::PopClipRect()
	{
		if (m_uClipDepth == 0)
		{
			// A Pop without a Push is a caller bug; ignore it rather than
			// recording a command that would unbalance the renderer's scissor.
			LOG_WARNING(kLogTag, "PopClipRect: the clip stack is empty.");
			return;
		}

		if (AddCommand(UiDrawCommandType::ClipPop) == nullptr)
		{
			return;
		}
		--m_uClipDepth;
	}

	void DrawList::AddRect(const UiRect& rect, const UiColor& color, float fCornerRadius)
	{
		if (rect.IsEmpty())
		{
			return;
		}

		UiDrawCommand* pCommand = AddCommand(UiDrawCommandType::Rect);
		if (pCommand == nullptr)
		{
			return;
		}
		pCommand->Rect = rect;
		pCommand->Color = color;
		pCommand->fCornerRadius = (fCornerRadius > 0.0f) ? fCornerRadius : 0.0f;
	}

	bool DrawList::AddTextRun(const UiTextRun& textRun, const char* pTextUtf8, uint32 uTextByteCount)
	{
		if (textRun.Rect.IsEmpty() || pTextUtf8 == nullptr || uTextByteCount == 0)
		{
			return false;
		}

		const uint32 uTextOffset = AppendText(pTextUtf8, uTextByteCount);
		if (uTextOffset == k_nInvalidUiTextOffset)
		{
			return false;
		}

		UiDrawCommand* pCommand = AddCommand(UiDrawCommandType::Text);
		if (pCommand == nullptr)
		{
			return false;
		}

		pCommand->uAuxiliary = textRun.uFontHandle;
		pCommand->Rect = textRun.Rect;
		pCommand->Color = textRun.Color;
		pCommand->uTextOffset = uTextOffset;
		pCommand->uTextLength = uTextByteCount;
		return true;
	}

	void DrawList::AddTexture(
		const UiRect& rect,
		uint32 uTextureId,
		const UiColor& tintColor,
		float fTexCoordU0,
		float fTexCoordV0,
		float fTexCoordU1,
		float fTexCoordV1)
	{
		if (rect.IsEmpty())
		{
			return;
		}

		UiDrawCommand* pCommand = AddCommand(UiDrawCommandType::Texture);
		if (pCommand == nullptr)
		{
			return;
		}
		pCommand->uAuxiliary = uTextureId;
		pCommand->Rect = rect;
		pCommand->Color = tintColor;
		pCommand->fTexCoordU0 = fTexCoordU0;
		pCommand->fTexCoordV0 = fTexCoordV0;
		pCommand->fTexCoordU1 = fTexCoordU1;
		pCommand->fTexCoordV1 = fTexCoordV1;
	}
}
