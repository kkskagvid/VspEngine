#include "Core/RuntimePCH.h"

#include <cmath>

#include "Core/Config.h"
#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/Logging/Log.h"
#include "Core/String/VspString.h"
#include "Render/GraphicsSystem.h"
#include "Render/UIRenderer.h"
#include "RHI/RenderCore.h"
#include "UI/TextSystem.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "UIRenderer";

	// The two entry points every engine pipeline was compiled with.
	static constexpr const char* k_nUiVertexEntryPoint = "PassVertex";
	static constexpr const char* k_nUiFragmentEntryPoint = "PassFragment";

	UIRenderer::UIRenderer()
	{
		// The UI's geometry ceilings are render policy, not engine truth: they
		// live in Resource/render.yaml with the rest of the renderer's limits.
		Config& config = Config::Get();
		static constexpr const char* k_pRenderConfigFileName = "render.yaml";
		if (!config.IsFileLoaded(k_pRenderConfigFileName))
		{
			VspString sConfigError;
			if (!config.LoadFile(k_pRenderConfigFileName, sConfigError))
			{
				LOG_ERROR(kLogTag, "The render policy '{}' could not be loaded: {}; the UI geometry is disabled.",
					k_pRenderConfigFileName, sConfigError.GetData());
				return;
			}
		}

		m_uMaxVertexCount = config.GetUInt32(k_pRenderConfigFileName, "uiRenderer.maxVertexCount");
		m_uMaxIndexCount = config.GetUInt32(k_pRenderConfigFileName, "uiRenderer.maxIndexCount");
		if (m_uMaxVertexCount == 0 || m_uMaxIndexCount == 0)
		{
			LOG_ERROR(kLogTag,
				"The render policy declares no UI geometry limit (uiRenderer.maxVertexCount / uiRenderer.maxIndexCount); "
				"the UI cannot be drawn.");
		}
	}

	UIRenderer::~UIRenderer()
	{
		Shutdown();
	}

	// -------------------------------------------------------------------------
	// Lifetime
	// -------------------------------------------------------------------------

	bool UIRenderer::Initialize()
	{
		if (m_bIsInitialized)
		{
			return true;
		}

		m_bIsInitialized = true;
		m_bHasReportedMissingPipeline = false;
		m_bHasReportedGeometryLimit = false;
		LOG_INFO(kLogTag, "UI renderer ready ({} byte vertex stride).", k_nVertexStrideByteCount);
		return true;
	}

	void UIRenderer::Shutdown()
	{
		DestroyPipeline();
		DestroyBuffers();

		m_Vertices.Clear();
		m_Indices.Clear();
		m_Batches.Clear();
		m_TextQuadScratch.Clear();
		m_uDrawCallCount = 0;
		m_bIsInitialized = false;
	}

	bool UIRenderer::IsInitialized() const
	{
		return m_bIsInitialized;
	}

	// -------------------------------------------------------------------------
	// Pipeline
	// -------------------------------------------------------------------------

	bool UIRenderer::CreatePipeline(
		const void* pVertexSpirv,
		uint32 uVertexSpirvByteCount,
		const void* pFragmentSpirv,
		uint32 uFragmentSpirvByteCount)
	{
		if (!m_bIsInitialized)
		{
			Initialize();
		}
		if (pVertexSpirv == nullptr || pFragmentSpirv == nullptr ||
			uVertexSpirvByteCount == 0 || uFragmentSpirvByteCount == 0)
		{
			VSP_RETURN_EMPTY(false, kLogTag, "CreatePipeline: the vertex or fragment SPIR-V module is empty.");
		}
		if (m_uPipeline != k_nInvalidRhiHandle)
		{
			LOG_ERROR(kLogTag, "CreatePipeline: the UI renderer already owns a pipeline.");
			return false;
		}

		GraphicsSystem& graphicsSystem = GraphicsSystem::Get();

		m_uVertexShader = graphicsSystem.CreateShader(
			RhiShaderStage::Vertex, k_nUiVertexEntryPoint, pVertexSpirv, uVertexSpirvByteCount);
		if (m_uVertexShader == k_nInvalidRhiHandle)
		{
			// CreateShader has logged why (no backend, invalid SPIR-V, ...).
			return false;
		}

		m_uFragmentShader = graphicsSystem.CreateShader(
			RhiShaderStage::Fragment, k_nUiFragmentEntryPoint, pFragmentSpirv, uFragmentSpirvByteCount);
		if (m_uFragmentShader == k_nInvalidRhiHandle)
		{
			graphicsSystem.DestroyShader(m_uVertexShader);
			m_uVertexShader = k_nInvalidRhiHandle;
			return false;
		}

		// The vertex layout has to match UiVertex and the class comment: the
		// attribute table is the contract between this renderer and the shader.
		RhiGraphicsPipelineState state;
		state.uVertexShader = m_uVertexShader;
		state.uFragmentShader = m_uFragmentShader;
		state.uVertexStride = k_nVertexStrideByteCount;
		state.VertexAttributes[0].nShaderLocation = static_cast<int32>(k_nPositionAttributeLocation);
		state.VertexAttributes[0].uComponentCount = 2;
		state.VertexAttributes[0].uByteOffset = 0;
		state.VertexAttributes[1].nShaderLocation = static_cast<int32>(k_nTexCoordAttributeLocation);
		state.VertexAttributes[1].uComponentCount = 2;
		state.VertexAttributes[1].uByteOffset = 8;
		state.VertexAttributes[2].nShaderLocation = static_cast<int32>(k_nColorAttributeLocation);
		state.VertexAttributes[2].uComponentCount = 4;
		state.VertexAttributes[2].uByteOffset = 16;
		state.uVertexAttributeCount = 3;
		state.eTopology = RhiPrimitiveTopology::TriangleList;
		state.eCullMode = RhiCullMode::None;
		state.bDepthTestEnabled = false;
		state.bDepthWriteEnabled = false;
		state.bBlendEnabled = true;
		state.uViewCount = 1;

		m_uPipeline = graphicsSystem.CreateGraphicsPipeline(state);
		if (m_uPipeline == k_nInvalidRhiHandle)
		{
			graphicsSystem.DestroyShader(m_uFragmentShader);
			graphicsSystem.DestroyShader(m_uVertexShader);
			m_uFragmentShader = k_nInvalidRhiHandle;
			m_uVertexShader = k_nInvalidRhiHandle;
			return false;
		}

		LOG_INFO(kLogTag, "UI pipeline created.");
		return true;
	}

	void UIRenderer::DestroyPipeline()
	{
		GraphicsSystem& graphicsSystem = GraphicsSystem::Get();
		if (m_uPipeline != k_nInvalidRhiHandle)
		{
			graphicsSystem.DestroyGraphicsPipeline(m_uPipeline);
			m_uPipeline = k_nInvalidRhiHandle;
		}
		if (m_uFragmentShader != k_nInvalidRhiHandle)
		{
			graphicsSystem.DestroyShader(m_uFragmentShader);
			m_uFragmentShader = k_nInvalidRhiHandle;
		}
		if (m_uVertexShader != k_nInvalidRhiHandle)
		{
			graphicsSystem.DestroyShader(m_uVertexShader);
			m_uVertexShader = k_nInvalidRhiHandle;
		}
	}

	bool UIRenderer::HasPipeline() const
	{
		return m_uPipeline != k_nInvalidRhiHandle;
	}

	// -------------------------------------------------------------------------
	// Geometry
	// -------------------------------------------------------------------------

	bool UIRenderer::IsVertexLimitReached() const
	{
		return m_Vertices.GetSize() >= m_uMaxVertexCount || m_Indices.GetSize() >= m_uMaxIndexCount;
	}

	void UIRenderer::AppendQuad(
		float fX,
		float fY,
		float fWidth,
		float fHeight,
		float fTexCoordU0,
		float fTexCoordV0,
		float fTexCoordU1,
		float fTexCoordV1,
		const UiColor& color)
	{
		if (fWidth <= 0.0f || fHeight <= 0.0f)
		{
			return;
		}
		if (m_Vertices.GetSize() + 4u > m_uMaxVertexCount || m_Indices.GetSize() + 6u > m_uMaxIndexCount)
		{
			if (!m_bHasReportedGeometryLimit)
			{
				m_bHasReportedGeometryLimit = true;
				LOG_WARNING(kLogTag,
					"The UI geometry reached its limit ({} vertex / {} index); further geometry is dropped this frame.",
					m_uMaxVertexCount, m_uMaxIndexCount);
			}
			return;
		}

		const uint32 uBaseVertex = static_cast<uint32>(m_Vertices.GetSize());

		UiVertex vertex;
		vertex.fColorRed = color.fRed;
		vertex.fColorGreen = color.fGreen;
		vertex.fColorBlue = color.fBlue;
		vertex.fColorAlpha = color.fAlpha;

		// Top-left
		vertex.fPositionX = fX;
		vertex.fPositionY = fY;
		vertex.fTexCoordU = fTexCoordU0;
		vertex.fTexCoordV = fTexCoordV0;
		m_Vertices.Add(vertex);
		// Top-right
		vertex.fPositionX = fX + fWidth;
		vertex.fTexCoordU = fTexCoordU1;
		m_Vertices.Add(vertex);
		// Bottom-right
		vertex.fPositionY = fY + fHeight;
		vertex.fTexCoordV = fTexCoordV1;
		m_Vertices.Add(vertex);
		// Bottom-left
		vertex.fPositionX = fX;
		vertex.fTexCoordU = fTexCoordU0;
		m_Vertices.Add(vertex);

		m_Indices.Add(uBaseVertex + 0u);
		m_Indices.Add(uBaseVertex + 1u);
		m_Indices.Add(uBaseVertex + 2u);
		m_Indices.Add(uBaseVertex + 0u);
		m_Indices.Add(uBaseVertex + 2u);
		m_Indices.Add(uBaseVertex + 3u);
	}

	uint32 UIRenderer::BuildGeometry(const DrawList& drawList)
	{
		m_Vertices.Clear();
		m_Indices.Clear();
		m_Batches.Clear();
		m_uDrawCallCount = 0;

		const ArrayList<char>& textPool = drawList.GetTextPool();
		const ArrayList<UiDrawCommand>& commands = drawList.GetCommands();

		// The clip stack is the command stream's own; batches split wherever it
		// changes, because one batch = one scissor + one draw.
		ArrayList<UiRect> clipStack;
		uint32 uBatchFirstIndex = 0;

		auto FlushBatch = [this, &clipStack, &uBatchFirstIndex]()
		{
			const uint32 uIndexCount = static_cast<uint32>(m_Indices.GetSize()) - uBatchFirstIndex;
			if (uIndexCount == 0)
			{
				return;
			}

			DrawBatch batch;
			batch.uFirstIndex = uBatchFirstIndex;
			batch.uIndexCount = uIndexCount;
			if (!clipStack.IsEmpty())
			{
				batch.bHasClipRect = true;
				batch.ClipRect = clipStack[clipStack.GetSize() - 1];
			}
			m_Batches.Add(batch);
			uBatchFirstIndex = static_cast<uint32>(m_Indices.GetSize());
		};

		for (size_t nCommandIndex = 0; nCommandIndex < commands.GetSize(); ++nCommandIndex)
		{
			const UiDrawCommand& command = commands[nCommandIndex];
			switch (command.eType)
			{
			case UiDrawCommandType::Rect:
				AppendQuad(
					command.Rect.fX, command.Rect.fY, command.Rect.fWidth, command.Rect.fHeight,
					0.0f, 0.0f, 0.0f, 0.0f, command.Color);
				break;

			case UiDrawCommandType::Texture:
				AppendQuad(
					command.Rect.fX, command.Rect.fY, command.Rect.fWidth, command.Rect.fHeight,
					command.fTexCoordU0, command.fTexCoordV0, command.fTexCoordU1, command.fTexCoordV1,
					command.Color);
				break;

			case UiDrawCommandType::Text:
			{
				const char* pText = (command.uTextOffset < textPool.GetSize())
					? (textPool.GetData() + command.uTextOffset)
					: nullptr;
				if (pText == nullptr || command.uTextLength == 0)
				{
					break;
				}

				Font* pFont = TextSystem::Get().FindFont(command.uAuxiliary);
				if (pFont == nullptr)
				{
					break;
				}

				// The atlas is white RGB with coverage in alpha, so the glyph
				// quads are coloured by multiplying with the run's colour.
				const VspString sText(pText);
				const uint32 uGlyphCount = pFont->LayoutText(sText, nullptr, 0);
				if (uGlyphCount == 0)
				{
					break;
				}

				m_TextQuadScratch.Clear();
				m_TextQuadScratch.Reserve(uGlyphCount);
				for (uint32 uGlyphIndex = 0; uGlyphIndex < uGlyphCount; ++uGlyphIndex)
				{
					m_TextQuadScratch.Add(TextGlyphQuad{});
				}
				pFont->LayoutText(sText, m_TextQuadScratch.GetData(), uGlyphCount);

				for (uint32 uGlyphIndex = 0; uGlyphIndex < uGlyphCount; ++uGlyphIndex)
				{
					const TextGlyphQuad& glyph = m_TextQuadScratch[uGlyphIndex];
					AppendQuad(
						command.Rect.fX + glyph.fLeft,
						command.Rect.fY + glyph.fTop,
						glyph.fRight - glyph.fLeft,
						glyph.fBottom - glyph.fTop,
						glyph.fU0, glyph.fV0, glyph.fU1, glyph.fV1,
						command.Color);
				}
				break;
			}

			case UiDrawCommandType::ClipPush:
			{
				FlushBatch();

				UiRect clipRect = command.Rect;
				if (!clipStack.IsEmpty())
				{
					clipRect = clipRect.Intersect(clipStack[clipStack.GetSize() - 1]);
				}
				clipStack.Add(clipRect);
				break;
			}

			case UiDrawCommandType::ClipPop:
				FlushBatch();
				if (!clipStack.IsEmpty())
				{
					clipStack.PopBack();
				}
				break;

			default:
				break;
			}
		}

		FlushBatch();
		return static_cast<uint32>(m_Batches.GetSize());
	}

	// -------------------------------------------------------------------------
	// GPU buffers
	// -------------------------------------------------------------------------

	uint32 UIRenderer::RoundBufferByteCount(uint32 uByteCount)
	{
		const uint32 uMinimumByteCount = 4096u;
		uint32 uCapacity = uMinimumByteCount;
		while (uCapacity < uByteCount && uCapacity < (1u << 30))
		{
			uCapacity <<= 1;
		}
		return (uCapacity < uByteCount) ? uByteCount : uCapacity;
	}

	bool UIRenderer::EnsureBuffers(uint32 uVertexByteCount, uint32 uIndexByteCount)
	{
		GraphicsSystem& graphicsSystem = GraphicsSystem::Get();
		if (!graphicsSystem.HasActiveBackend())
		{
			LOG_ERROR(kLogTag, "EnsureBuffers: no graphics backend is registered.");
			return false;
		}

		if (m_uVertexBuffer == k_nInvalidRhiHandle || m_uVertexBufferCapacityBytes < uVertexByteCount)
		{
			if (m_uVertexBuffer != k_nInvalidRhiHandle)
			{
				graphicsSystem.DestroyBuffer(m_uVertexBuffer);
				m_uVertexBuffer = k_nInvalidRhiHandle;
				m_uVertexBufferCapacityBytes = 0;
			}

			RhiBufferDescriptor descriptor;
			descriptor.uByteSize = RoundBufferByteCount(uVertexByteCount);
			descriptor.eUsage = RhiBufferUsage::Vertex;
			descriptor.bIsDynamic = true;
			m_uVertexBuffer = graphicsSystem.CreateBuffer(descriptor);
			if (m_uVertexBuffer == k_nInvalidRhiHandle)
			{
				return false;
			}
			m_uVertexBufferCapacityBytes = descriptor.uByteSize;
		}

		if (m_uIndexBuffer == k_nInvalidRhiHandle || m_uIndexBufferCapacityBytes < uIndexByteCount)
		{
			if (m_uIndexBuffer != k_nInvalidRhiHandle)
			{
				graphicsSystem.DestroyBuffer(m_uIndexBuffer);
				m_uIndexBuffer = k_nInvalidRhiHandle;
				m_uIndexBufferCapacityBytes = 0;
			}

			RhiBufferDescriptor descriptor;
			descriptor.uByteSize = RoundBufferByteCount(uIndexByteCount);
			descriptor.eUsage = RhiBufferUsage::Index;
			descriptor.bIsDynamic = true;
			m_uIndexBuffer = graphicsSystem.CreateBuffer(descriptor);
			if (m_uIndexBuffer == k_nInvalidRhiHandle)
			{
				return false;
			}
			m_uIndexBufferCapacityBytes = descriptor.uByteSize;
		}

		return true;
	}

	void UIRenderer::DestroyBuffers()
	{
		GraphicsSystem& graphicsSystem = GraphicsSystem::Get();
		if (m_uVertexBuffer != k_nInvalidRhiHandle)
		{
			graphicsSystem.DestroyBuffer(m_uVertexBuffer);
			m_uVertexBuffer = k_nInvalidRhiHandle;
		}
		if (m_uIndexBuffer != k_nInvalidRhiHandle)
		{
			graphicsSystem.DestroyBuffer(m_uIndexBuffer);
			m_uIndexBuffer = k_nInvalidRhiHandle;
		}
		m_uVertexBufferCapacityBytes = 0;
		m_uIndexBufferCapacityBytes = 0;
	}

	// -------------------------------------------------------------------------
	// Frame recording
	// -------------------------------------------------------------------------

	void UIRenderer::ReportMissingPipeline()
	{
		if (!m_bHasReportedMissingPipeline)
		{
			m_bHasReportedMissingPipeline = true;
			LOG_WARNING(kLogTag,
				"Render: the UI renderer has no pipeline yet; the draw list was built but nothing was recorded. "
				"Call CreatePipeline() with the UI SPIR-V modules.");
		}
	}

	uint32 UIRenderer::Render(
		RenderCore& renderCore,
		const DrawList& drawList,
		float fViewportWidth,
		float fViewportHeight)
	{
		if (!m_bIsInitialized)
		{
			LOG_ERROR(kLogTag, "Render: the UI renderer is not initialized.");
			return 0;
		}

		BuildGeometry(drawList);
		if (m_Vertices.IsEmpty() || m_Indices.IsEmpty())
		{
			return 0;
		}
		if (m_uPipeline == k_nInvalidRhiHandle)
		{
			ReportMissingPipeline();
			return 0;
		}

		const uint32 uVertexByteCount = static_cast<uint32>(m_Vertices.GetSize()) * sizeof(UiVertex);
		const uint32 uIndexByteCount = static_cast<uint32>(m_Indices.GetSize()) * sizeof(uint32);

		GraphicsSystem& graphicsSystem = GraphicsSystem::Get();
		if (!EnsureBuffers(uVertexByteCount, uIndexByteCount))
		{
			return 0;
		}
		if (!graphicsSystem.UpdateBuffer(
			m_uVertexBuffer, 0, m_Vertices.GetData(), uVertexByteCount))
		{
			return 0;
		}
		if (!graphicsSystem.UpdateBuffer(
			m_uIndexBuffer, 0, m_Indices.GetData(), uIndexByteCount))
		{
			return 0;
		}

		// Everything a UI draw needs, recorded into the caller's frame: full
		// viewport, the UI pipeline, the two dynamic buffers, then one scissor +
		// draw per clip batch.
		if (fViewportWidth > 0.0f && fViewportHeight > 0.0f)
		{
			renderCore.SetViewport(0.0f, 0.0f, fViewportWidth, fViewportHeight);
		}

		renderCore.BindPipeline(m_uPipeline);
		renderCore.BindVertexBuffer(m_uVertexBuffer);
		renderCore.BindIndexBuffer(m_uIndexBuffer);

		const int32 nFullScissorX = 0;
		const int32 nFullScissorY = 0;
		const uint32 uFullScissorWidth = static_cast<uint32>((fViewportWidth > 0.0f) ? fViewportWidth : 0.0f);
		const uint32 uFullScissorHeight = static_cast<uint32>((fViewportHeight > 0.0f) ? fViewportHeight : 0.0f);

		for (size_t nBatchIndex = 0; nBatchIndex < m_Batches.GetSize(); ++nBatchIndex)
		{
			const DrawBatch& batch = m_Batches[nBatchIndex];
			if (batch.bHasClipRect)
			{
				const int32 nClipX = static_cast<int32>(std::floor(batch.ClipRect.fX));
				const int32 nClipY = static_cast<int32>(std::floor(batch.ClipRect.fY));
				const int32 nClipRight = static_cast<int32>(std::ceil(batch.ClipRect.GetRight()));
				const int32 nClipBottom = static_cast<int32>(std::ceil(batch.ClipRect.GetBottom()));
				const uint32 uClipWidth = static_cast<uint32>((nClipRight > nClipX) ? (nClipRight - nClipX) : 0);
				const uint32 uClipHeight = static_cast<uint32>((nClipBottom > nClipY) ? (nClipBottom - nClipY) : 0);
				renderCore.SetScissor(nClipX, nClipY, uClipWidth, uClipHeight);
			}
			else
			{
				renderCore.SetScissor(nFullScissorX, nFullScissorY, uFullScissorWidth, uFullScissorHeight);
			}

			renderCore.DrawIndexed(batch.uIndexCount, batch.uFirstIndex, 0);
		}

		m_uDrawCallCount = static_cast<uint32>(m_Batches.GetSize());
		return m_uDrawCallCount;
	}

	// -------------------------------------------------------------------------
	// Observers
	// -------------------------------------------------------------------------

	uint32 UIRenderer::GetVertexCount() const
	{
		return static_cast<uint32>(m_Vertices.GetSize());
	}

	uint32 UIRenderer::GetIndexCount() const
	{
		return static_cast<uint32>(m_Indices.GetSize());
	}

	uint32 UIRenderer::GetDrawCallCount() const
	{
		return m_uDrawCallCount;
	}

	uint32 UIRenderer::GetVertexBufferCapacityBytes() const
	{
		return m_uVertexBufferCapacityBytes;
	}

	uint32 UIRenderer::GetIndexBufferCapacityBytes() const
	{
		return m_uIndexBufferCapacityBytes;
	}

	RhiBufferHandle UIRenderer::GetVertexBuffer() const
	{
		return m_uVertexBuffer;
	}

	RhiBufferHandle UIRenderer::GetIndexBuffer() const
	{
		return m_uIndexBuffer;
	}

	RhiPipelineHandle UIRenderer::GetPipeline() const
	{
		return m_uPipeline;
	}
}
