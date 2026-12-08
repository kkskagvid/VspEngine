#pragma once

#include "Core/Core.h"
#include "Core/Templates/ArrayList.h"
#include "RHI/IGraphics.h"
#include "RHI/RhiTypes.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// GraphicsSystem
	// -------------------------------------------------------------------------
	// The single native entry point of the wrapped graphics API. The engine
	// registers the live backend here; the NativeExports forward every managed
	// call (resource creation, pipeline building) into it.
	//
	// It also owns the graphics-pipeline builders: because the managed side
	// assembles pipeline state piecewise over the interop boundary (one call
	// per shader, vertex element, topology, ...), the partially built state
	// lives here between the calls and BuildPipelineFromBuilder() turns it into
	// a real pipeline in the backend.
	//
	// Every function logs its own errors and never throws; resource creation
	// returns k_nInvalidRhiHandle when the backend is missing or refused.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList member: header-only template.
	class RUNTIME_API GraphicsSystem
	{
	public:
		static GraphicsSystem& Get();

		// -------- Frame --------
		// The graphics system does NOT own a frame: it owns the RECORDED COMMAND
		// LIST of one (RenderCore) and the backend that plays it back. The frame
		// itself - when it starts, what accumulates in it, when it ends - belongs
		// to GameEngine (Core/Engine.h), which the host drives once per
		// frame and which opens the command list through RenderCore.
		//
		// A render pipeline records INTO the frame it was handed and never opens
		// or closes one; the managed side only ever CLOSES the recorded list by
		// submitting it (VspRhi_EndFrame).

		// -------- Active backend --------
		// The engine sets the backend once it is initialized and clears it
		// before the backend goes away.
		void SetActiveBackend(IGraphics* pBackend) { m_pActiveBackend = pBackend; }
		IGraphics* GetActiveBackend() const { return m_pActiveBackend; }
		bool HasActiveBackend() const { return m_pActiveBackend != nullptr; }

		// -------- Buffers --------
		RhiBufferHandle CreateBuffer(const RhiBufferDescriptor& descriptor);
		void DestroyBuffer(RhiBufferHandle uBuffer);
		bool UpdateBuffer(RhiBufferHandle uBuffer, uint32 uByteOffset, const void* pData, uint32 uByteCount);

		// -------- Shaders --------
		RhiShaderHandle CreateShader(
			RhiShaderStage eStage,
			const char* pEntryPointName,
			const void* pSpirvCode,
			uint32 uByteCount);
		void DestroyShader(RhiShaderHandle uShader);

		// -------- Textures (bindless slots) --------
		RhiTextureHandle CreateTexture(const RhiTextureDescriptor& descriptor, const void* pPixelDataRgba8);
		void DestroyTexture(RhiTextureHandle uTexture);
		int32 GetTextureBindlessSlot(RhiTextureHandle uTexture) const;

		// -------- Offscreen render targets --------
		RhiRenderTargetHandle CreateRenderTarget(const RhiRenderTargetDescriptor& descriptor);
		void DestroyRenderTarget(RhiRenderTargetHandle uRenderTarget);
		int32 GetRenderTargetBindlessSlot(
			RhiRenderTargetHandle uRenderTarget,
			RhiRenderTargetAttachment eAttachment) const;
		void GetRenderTargetExtent(
			RhiRenderTargetHandle uRenderTarget,
			uint32& outWidth,
			uint32& outHeight) const;
		uint32 GetRenderTargetViewCount(RhiRenderTargetHandle uRenderTarget) const;
		bool ReadRenderTargetViewPixel(
			RhiRenderTargetHandle uRenderTarget,
			uint32 uViewIndex,
			uint32 uX,
			uint32 uY,
			uint32& outPixelRgba8) const;
		uint32 GetBindlessTextureCapacity() const;
		uint32 GetMaxMultiviewViewCount() const;

		// -------- Pipelines --------
		RhiPipelineHandle CreateGraphicsPipeline(const RhiGraphicsPipelineState& state);
		void DestroyGraphicsPipeline(RhiPipelineHandle uPipeline);

		// -------- Back buffer --------
		uint32 GetBackbufferWidth() const;
		uint32 GetBackbufferHeight() const;

		// -------- Pipeline state builders --------
		// The state assembles piecewise because every field crosses the interop
		// boundary as its own call; k_nMaxPipelineBuilderCount builders may be
		// open at the same time.
		RhiPipelineBuilderHandle CreatePipelineBuilder();
		void DestroyPipelineBuilder(RhiPipelineBuilderHandle uBuilder);

		void PipelineBuilderSetShader(RhiPipelineBuilderHandle uBuilder, RhiShaderStage eStage, RhiShaderHandle uShader);
		void PipelineBuilderSetVertexStride(RhiPipelineBuilderHandle uBuilder, uint32 uVertexStride);
		void PipelineBuilderAddVertexAttribute(
			RhiPipelineBuilderHandle uBuilder,
			int32 nShaderLocation,
			uint32 uComponentCount,
			uint32 uByteOffset);
		void PipelineBuilderSetTopology(RhiPipelineBuilderHandle uBuilder, RhiPrimitiveTopology eTopology);
		void PipelineBuilderSetCullMode(RhiPipelineBuilderHandle uBuilder, RhiCullMode eCullMode);
		void PipelineBuilderSetDepthState(
			RhiPipelineBuilderHandle uBuilder,
			bool bDepthTestEnabled,
			bool bDepthWriteEnabled,
			RhiCompareOperation eDepthCompare);
		void PipelineBuilderSetBlendEnabled(RhiPipelineBuilderHandle uBuilder, bool bBlendEnabled);
		void PipelineBuilderSetViewCount(RhiPipelineBuilderHandle uBuilder, uint32 uViewCount);

		// Creates the backend pipeline from the assembled state and releases the
		// builder; returns k_nInvalidRhiHandle when the state is incomplete.
		RhiPipelineHandle BuildPipelineFromBuilder(RhiPipelineBuilderHandle uBuilder);

		// Releases every builder (engine shutdown).
		void ClearPipelineBuilders();

	private:
		// The registry in Core/EngineServices.h owns this service's storage and
		// lifetime, so it has to be able to construct it.
		friend class EngineServices;

		// Reads the renderer's builder policy from EngineSettings::Subsystem.Render
		// (the validated view of Resource/render.yaml) once, on first use
		// (rhi.maxPipelineBuilderCount clamped to the documented capacity
		// k_nMaxPipelineBuilderCount); it does not open the document.
		GraphicsSystem();

		// One open pipeline-state assembly.
		struct PipelineBuilderEntry
		{
			bool bIsActive = false;
			RhiGraphicsPipelineState State;
		};

		PipelineBuilderEntry* FindPipelineBuilder(RhiPipelineBuilderHandle uBuilder);
		const PipelineBuilderEntry* FindPipelineBuilder(RhiPipelineBuilderHandle uBuilder) const;

		IGraphics* m_pActiveBackend = nullptr;
		ArrayList<PipelineBuilderEntry> m_PipelineBuilders;

		// Builders this run may hold open; 0 means the configuration named no
		// limit and creation is refused with the read error in the log.
		uint32 m_uMaxPipelineBuilderCount = 0;
	};
#pragma warning(pop)
}
