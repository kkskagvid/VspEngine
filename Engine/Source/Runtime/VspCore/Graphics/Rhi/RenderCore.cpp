#include "RuntimePCH.h"

#include <cstring>

#include "Core/EngineServices.h"
#include "Core/Logging/Log.h"
#include "Graphics/Rhi/RenderCore.h"
#include "Graphics/ShaderBindings.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "RenderCore";

	RenderCore& RenderCore::Get()
	{
		// The registry owns this service: it is created here on first use,
		// reports a lookup from any thread but the one that created it, and is
		// destroyed explicitly by EngineServices::ShutdownAll().
		return EngineServices::GetService<RenderCore>("RenderCore");
	}

	// -------------------------------------------------------------------------
	// Frame lifetime
	// -------------------------------------------------------------------------

	void RenderCore::BeginFrame()
	{
		m_bFrameBegun = true;
		m_bFrameEnded = false;
		m_bCommandLimitReported = false;
		m_bDrawConstantLimitReported = false;
		m_uDrawConstantCount = 0;
		m_Commands.Clear();
	}

	void RenderCore::EndFrame()
	{
		if (!m_bFrameBegun)
		{
			// EndFrame without BeginFrame is ignored: the frame stays invalid
			// and the backend falls back to its default frame.
			LOG_WARNING(kLogTag, "EndFrame called without BeginFrame; the frame is ignored.");
			return;
		}

		m_bFrameEnded = true;
	}

	void RenderCore::ResetCommands()
	{
		m_bFrameBegun = false;
		m_bFrameEnded = false;
		m_bCommandLimitReported = false;
		m_bDrawConstantLimitReported = false;
		m_uDrawConstantCount = 0;
		m_Commands.Clear();
	}

	void RenderCore::SetClearColor(float fColorR, float fColorG, float fColorB, float fColorA)
	{
		m_ClearColor.fColorR = fColorR;
		m_ClearColor.fColorG = fColorG;
		m_ClearColor.fColorB = fColorB;
		m_ClearColor.fColorA = fColorA;
	}

	// -------------------------------------------------------------------------
	// Command recording
	// -------------------------------------------------------------------------

	RhiCommand& RenderCore::AddCommand(RhiCommandType eType)
	{
		if (m_Commands.GetSize() >= k_nMaxRecordedCommandCount)
		{
			if (!m_bCommandLimitReported)
			{
				LOG_WARNING(kLogTag, "Frame command limit ({}) reached; further commands are dropped.",
					k_nMaxRecordedCommandCount);
				m_bCommandLimitReported = true;
			}
			// Hand the caller a scratch command: recording stays valid, the
			// backend never sees it.
			m_DiscardedCommand = RhiCommand();
			m_DiscardedCommand.eType = eType;
			return m_DiscardedCommand;
		}

		RhiCommand command;
		command.eType = eType;
		return m_Commands.Add(command);
	}

	void RenderCore::BeginRenderPass()
	{
		AddCommand(RhiCommandType::BeginRenderPass);
	}

	void RenderCore::EndRenderPass()
	{
		AddCommand(RhiCommandType::EndRenderPass);
	}

	void RenderCore::SetViewport(float fX, float fY, float fWidth, float fHeight)
	{
		RhiCommand& command = AddCommand(RhiCommandType::SetViewport);
		command.fValue[0] = fX;
		command.fValue[1] = fY;
		command.fValue[2] = fWidth;
		command.fValue[3] = fHeight;
	}

	void RenderCore::SetScissor(int32 nX, int32 nY, uint32 uWidth, uint32 uHeight)
	{
		RhiCommand& command = AddCommand(RhiCommandType::SetScissor);
		command.uValueA = static_cast<uint32>(nX);
		command.uValueB = static_cast<uint32>(nY);
		command.uValueC = uWidth;
		command.uValueD = uHeight;
	}

	void RenderCore::BindPipeline(RhiPipelineHandle uPipeline)
	{
		RhiCommand& command = AddCommand(RhiCommandType::BindPipeline);
		command.uResourceHandle = uPipeline;
	}

	void RenderCore::BindVertexBuffer(RhiBufferHandle uVertexBuffer)
	{
		RhiCommand& command = AddCommand(RhiCommandType::BindVertexBuffer);
		command.uResourceHandle = uVertexBuffer;
	}

	void RenderCore::BindIndexBuffer(RhiBufferHandle uIndexBuffer)
	{
		RhiCommand& command = AddCommand(RhiCommandType::BindIndexBuffer);
		command.uResourceHandle = uIndexBuffer;
	}

	void RenderCore::SetDrawConstants(const void* pData, uint32 uByteCount)
	{
		if (uByteCount == 0 || pData == nullptr)
		{
			LOG_WARNING(kLogTag, "SetDrawConstants called with no data; the command is ignored.");
			return;
		}
		if (uByteCount > k_nMaxDrawConstantByteCount)
		{
			LOG_ERROR(kLogTag, "A per-draw constant block of {} bytes exceeds the {} byte range the engine binds.",
				uByteCount, k_nMaxDrawConstantByteCount);
			return;
		}
		if (m_uDrawConstantCount >= ShaderBindings::k_nMaxDrawConstantBufferCount)
		{
			if (!m_bDrawConstantLimitReported)
			{
				LOG_ERROR(kLogTag, "Frame constant-block limit ({}) reached; the block of this draw is not set.",
					ShaderBindings::k_nMaxDrawConstantBufferCount);
				m_bDrawConstantLimitReported = true;
			}
			return;
		}

		RhiCommand& command = AddCommand(RhiCommandType::SetDrawConstants);
		command.uValueA = uByteCount;
		memcpy(command.DrawConstantBytes, pData, uByteCount);
		++m_uDrawConstantCount;
	}

	void RenderCore::Draw(uint32 uVertexCount, uint32 uFirstVertex)
	{
		RhiCommand& command = AddCommand(RhiCommandType::Draw);
		command.uValueA = uVertexCount;
		command.uValueB = uFirstVertex;
	}

	void RenderCore::DrawIndexed(uint32 uIndexCount, uint32 uFirstIndex, uint32 uFirstVertex)
	{
		RhiCommand& command = AddCommand(RhiCommandType::DrawIndexed);
		command.uValueA = uIndexCount;
		command.uValueB = uFirstIndex;
		command.uValueC = uFirstVertex;
	}
}
