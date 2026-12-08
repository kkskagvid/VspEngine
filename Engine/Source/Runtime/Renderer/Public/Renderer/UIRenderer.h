#pragma once

#include <cstdint>

#include "Core/Core.h"
#include "Core/Templates/ArrayList.h"
#include "RHI/RhiTypes.h"
#include "Renderer/UI/DrawList.h"
#include "Renderer/UI/Font.h"

namespace Vsp
{
	class RenderCore;
	class Font;

	// -------------------------------------------------------------------------
	// UIRenderer
	// -------------------------------------------------------------------------
	// Consumes the UI's DrawList (UI/DrawList.h) and records it through the
	// wrapped graphics API:
	//
	//   DrawList -> UiVertex/UiIndex stream -> dynamic vertex + index buffers
	//            -> one indexed draw per CLIP BATCH, with the pipeline bound.
	//
	// Geometry comes from THREE kinds of command:
	//   * Rect    - a coloured quad (the fill every panel/button/background is);
	//   * Texture - a textured quad (the caller's texture id addresses the UI
	//               texture set the render pipeline owns);
	//   * Text    - a run expanded into glyph quads through UI/TextSystem, with
	//               the font's coverage atlas UVs, exactly as Font::LayoutText
	//               shapes it.
	// ClipPush/ClipPop split the stream into batches; a batch is one scissor and
	// one draw, so clipping costs no pipeline state beyond SetScissor.
	//
	// The renderer OWNS its GPU resources (two buffers and one pipeline) and
	// releases them in Shutdown(). The pipeline needs SPIR-V the native UI does
	// not ship; the render pipeline hands it over with CreatePipeline(). Until
	// then Render() builds and uploads nothing and reports "no pipeline" once -
	// it never records a draw with an invalid pipeline.
	//
	// The pipeline's vertex layout is fixed by this renderer and must match the
	// shader it is built with:
	//   location 0: float2 position (offset 0)
	//   location 1: float2 texcoord (offset 8)
	//   location 2: float4 colour   (offset 16)
	// (32-byte stride, matching UiVertex.)
	//
	// The caller owns the frame and its render pass: UIRenderer records INTO the
	// command list the caller already opened, after whatever 3D content came
	// before it. Nothing here throws; failures are logged and reported by the
	// return value.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList members: header-only templates.
	class RUNTIME_API UIRenderer
	{
	public:
		// Vertex layout the pipeline is built with (see the class comment).
		static constexpr uint32 k_nVertexStrideByteCount = 32;
		static constexpr uint32 k_nPositionAttributeLocation = 0;
		static constexpr uint32 k_nTexCoordAttributeLocation = 1;
		static constexpr uint32 k_nColorAttributeLocation = 2;

		// A single frame's UI geometry is bounded by the validated render.yaml
		// typed view ("uiRenderer.maxVertexCount" / "uiRenderer.maxIndexCount",
		// read from EngineSettings::Subsystem.Render in the constructor); an
		// interface that exceeds the configured bound is clipped
		// with a warning rather than growing without limit. The strides and
		// shader attribute locations below are CONTRACTS with the UI pipeline's
		// shader and stay in code.

		// Reads its geometry bounds from the validated Resource/render.yaml typed
		// view once; it does not open the document.
		UIRenderer();
		~UIRenderer();

		UIRenderer(const UIRenderer&) = delete;
		UIRenderer& operator=(const UIRenderer&) = delete;

		// -------- Lifetime --------
		// Prepares the renderer. The GPU buffers are created lazily by the first
		// Render() that has geometry (and need an active graphics backend), so
		// Initialize() is a state change, not a device call.
		bool Initialize();
		void Shutdown();

		bool IsInitialized() const;

		// Creates the UI pipeline from the two SPIR-V modules (entry points
		// PassVertex / PassFragment, like every engine pipeline). The pipeline
		// state is UI-specific: triangle list, no culling, no depth, alpha
		// blending on. Returns false after logging when a stage or the pipeline
		// could not be created.
		bool CreatePipeline(
			const void* pVertexSpirv,
			uint32 uVertexSpirvByteCount,
			const void* pFragmentSpirv,
			uint32 uFragmentSpirvByteCount);

		void DestroyPipeline();
		bool HasPipeline() const;

		// -------- Frame recording --------
		// Builds the geometry of drawList, uploads it and records the pipeline,
		// buffer, scissor and draw commands into renderCore. Returns the number of
		// indexed draws recorded (0 when the list is empty, the renderer is not
		// initialized, or no pipeline has been created yet).
		uint32 Render(RenderCore& renderCore, const DrawList& drawList,
			float fViewportWidth, float fViewportHeight);

		// -------- Observers --------
		uint32 GetVertexCount() const;
		uint32 GetIndexCount() const;
		uint32 GetDrawCallCount() const;

		// Bounds of the geometry that was built (indices into DrawList are
		// expanded, so these are what Render() uploads).
		uint32 GetVertexBufferCapacityBytes() const;
		uint32 GetIndexBufferCapacityBytes() const;

		RhiBufferHandle GetVertexBuffer() const;
		RhiBufferHandle GetIndexBuffer() const;
		RhiPipelineHandle GetPipeline() const;

		// Builds the vertex/index stream of drawList without any RHI call.
		// Returns the number of batches (clip regions) that would be drawn; the
		// result is what Render() uploads and draws.
		uint32 BuildGeometry(const DrawList& drawList);

	private:
		// One clipped run of indices: a scissor and the indices drawn with it.
		struct DrawBatch
		{
			uint32 uFirstIndex = 0;
			uint32 uIndexCount = 0;
			bool bHasClipRect = false;
			UiRect ClipRect;
		};

		// Appends one textured quad (4 vertices, 6 indices) to the streams.
		void AppendQuad(
			float fX,
			float fY,
			float fWidth,
			float fHeight,
			float fTexCoordU0,
			float fTexCoordV0,
			float fTexCoordU1,
			float fTexCoordV1,
			const UiColor& color);

		bool IsVertexLimitReached() const;

		// Creates or resizes the dynamic buffers to hold at least the given byte
		// counts. Returns false when no backend is available or creation failed.
		bool EnsureBuffers(uint32 uVertexByteCount, uint32 uIndexByteCount);

		// Releases the two buffers (Shutdown/DestroyPipeline path).
		void DestroyBuffers();

		// Rounds a byte count up to the next power of two (with a floor), the
		// size a buffer is recreated at.
		static uint32 RoundBufferByteCount(uint32 uByteCount);

		void ReportMissingPipeline();

		// -------- GPU resources (owned) --------
		RhiBufferHandle m_uVertexBuffer = k_nInvalidRhiHandle;
		RhiBufferHandle m_uIndexBuffer = k_nInvalidRhiHandle;
		RhiPipelineHandle m_uPipeline = k_nInvalidRhiHandle;
		RhiShaderHandle m_uVertexShader = k_nInvalidRhiHandle;
		RhiShaderHandle m_uFragmentShader = k_nInvalidRhiHandle;

		uint32 m_uVertexBufferCapacityBytes = 0;
		uint32 m_uIndexBufferCapacityBytes = 0;

		// -------- The geometry being built --------
		ArrayList<UiVertex> m_Vertices;
		ArrayList<uint32> m_Indices;
		ArrayList<DrawBatch> m_Batches;

		// Scratch space for Font::LayoutText: reused between text runs so shaping
		// a frame does not allocate per run.
		ArrayList<TextGlyphQuad> m_TextQuadScratch;

		// -------- State --------
		bool m_bIsInitialized = false;
		bool m_bHasReportedMissingPipeline = false;
		bool m_bHasReportedGeometryLimit = false;
		uint32 m_uDrawCallCount = 0;

		// Geometry bounds from the validated render.yaml typed view; 0 means the
		// host never validated the configuration (reported in the constructor) and
		// BuildGeometry refuses to produce a stream.
		uint32 m_uMaxVertexCount = 0;
		uint32 m_uMaxIndexCount = 0;
	};
#pragma warning(pop)
}
