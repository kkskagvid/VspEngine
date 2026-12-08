#include "Core/RuntimePCH.h"

#include "Core/Logging/Log.h"
#include "Renderer/UI/NativeUiSettings.h"
#include "Renderer/UI/WidgetCommand.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "WidgetCommandBuffer";

	WidgetCommandBuffer::WidgetCommandBuffer()
	{
		const NativeUiSettings& settings = GetNativeUiSettings();
		m_uMaxCommandCount = settings.uWidgetCommandMaxCommandCount;
		m_uMaxTextPoolByteSize = settings.uWidgetCommandTextPoolByteCount;
	}

	void WidgetCommandBuffer::Clear()
	{
		m_Commands.Clear();
		m_TextPool.Clear();
		m_uClipDepth = 0;
		m_uDroppedCommandCount = 0;
	}

	UiDrawCommand* WidgetCommandBuffer::AddCommand(UiDrawCommandType eType)
	{
		if (m_Commands.GetSize() >= m_uMaxCommandCount)
		{
			if (!m_bHasReportedCommandOverflow)
			{
				m_bHasReportedCommandOverflow = true;
				LOG_WARNING(kLogTag,
					"The widget command buffer reached its {} command limit; further pushes are dropped.",
					m_uMaxCommandCount);
			}
			++m_uDroppedCommandCount;
			return nullptr;
		}

		UiDrawCommand command;
		command.eType = eType;
		return &m_Commands.Add(command);
	}

	uint32 WidgetCommandBuffer::AppendText(const char* pTextUtf8, uint32 uTextByteCount)
	{
		if (pTextUtf8 == nullptr || uTextByteCount == 0)
		{
			return k_nInvalidTextOffset;
		}

		const size_t nRequiredByteCount = static_cast<size_t>(uTextByteCount) + 1u;
		const size_t nPoolByteCount = static_cast<size_t>(m_TextPool.GetSize());
		if (nPoolByteCount + nRequiredByteCount > m_uMaxTextPoolByteSize)
		{
			if (!m_bHasReportedTextPoolOverflow)
			{
				m_bHasReportedTextPoolOverflow = true;
				LOG_WARNING(kLogTag,
					"The widget command buffer's text pool reached its {} byte limit; further text is dropped.",
					m_uMaxTextPoolByteSize);
			}
			return k_nInvalidTextOffset;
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

	void WidgetCommandBuffer::PushRect(const UiRect& rect, const UiColor& color, float fCornerRadius)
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

	bool WidgetCommandBuffer::PushText(
		uint32 uFontHandle,
		const UiRect& rect,
		const UiColor& color,
		const char* pTextUtf8,
		uint32 uTextByteCount)
	{
		if (rect.IsEmpty())
		{
			return false;
		}

		const uint32 uTextOffset = AppendText(pTextUtf8, uTextByteCount);
		if (uTextOffset == k_nInvalidTextOffset)
		{
			return false;
		}

		UiDrawCommand* pCommand = AddCommand(UiDrawCommandType::Text);
		if (pCommand == nullptr)
		{
			return false;
		}

		pCommand->uAuxiliary = uFontHandle;
		pCommand->Rect = rect;
		pCommand->Color = color;
		pCommand->uTextOffset = uTextOffset;
		pCommand->uTextLength = uTextByteCount;
		return true;
	}

	void WidgetCommandBuffer::PushTexture(
		uint32 uTextureId,
		const UiRect& rect,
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

	void WidgetCommandBuffer::PushClipRect(const UiRect& clipRect)
	{
		UiDrawCommand* pCommand = AddCommand(UiDrawCommandType::ClipPush);
		if (pCommand == nullptr)
		{
			return;
		}
		pCommand->Rect = clipRect;
		++m_uClipDepth;
	}

	void WidgetCommandBuffer::PopClipRect()
	{
		if (m_uClipDepth == 0)
		{
			LOG_WARNING(kLogTag, "PopClipRect: the clip stack is empty.");
			return;
		}

		if (AddCommand(UiDrawCommandType::ClipPop) == nullptr)
		{
			return;
		}
		--m_uClipDepth;
	}

	uint32 WidgetCommandBuffer::AppendTo(DrawList& outDrawList) const
	{
		uint32 uAppendedCommandCount = 0;
		for (size_t nCommandIndex = 0; nCommandIndex < m_Commands.GetSize(); ++nCommandIndex)
		{
			const UiDrawCommand& command = m_Commands[nCommandIndex];
			switch (command.eType)
			{
			case UiDrawCommandType::Rect:
				outDrawList.AddRect(command.Rect, command.Color, command.fCornerRadius);
				break;

			case UiDrawCommandType::Text:
			{
				UiTextRun textRun;
				textRun.uFontHandle = command.uAuxiliary;
				textRun.uTextOffset = command.uTextOffset;
				textRun.uTextLength = command.uTextLength;
				textRun.Rect = command.Rect;
				textRun.Color = command.Color;

				// This buffer's pool is what the recorded offset addresses; the
				// draw list owns its own copy, made here.
				const char* pText = (command.uTextOffset < m_TextPool.GetSize())
					? (m_TextPool.GetData() + command.uTextOffset)
					: nullptr;
				if (pText == nullptr)
				{
					continue;
				}
				outDrawList.AddTextRun(textRun, pText, command.uTextLength);
				break;
			}

			case UiDrawCommandType::Texture:
				outDrawList.AddTexture(
					command.Rect, command.uAuxiliary, command.Color,
					command.fTexCoordU0, command.fTexCoordV0, command.fTexCoordU1, command.fTexCoordV1);
				break;

			case UiDrawCommandType::ClipPush:
				outDrawList.PushClipRect(command.Rect);
				break;

			case UiDrawCommandType::ClipPop:
				outDrawList.PopClipRect();
				break;

			default:
				continue;
			}
			++uAppendedCommandCount;
		}
		return uAppendedCommandCount;
	}
}
