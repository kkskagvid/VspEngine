#pragma once

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Wrapped graphics API - shared types
	// -------------------------------------------------------------------------
	// The native layer exports the graphics API it already wrapped (device
	// resource creation plus a recorded command list). The managed render
	// pipeline is the only caller: it owns the flow of a frame and talks to
	// Vulkan exclusively through these types, so no managed code ever sees a
	// VkBuffer, VkPipeline or VkRenderPass.
	//
	// Every handle is an opaque 1-based index into the backend's resource
	// tables; 0 always means "invalid" and every create function returns 0 on
	// failure (the backend logs the reason through the engine Log module).
	// -------------------------------------------------------------------------

	using RhiBufferHandle = uint32;
	using RhiShaderHandle = uint32;
	using RhiTextureHandle = uint32;
	using RhiPipelineHandle = uint32;
	using RhiPipelineBuilderHandle = uint32;
	using RhiRenderTargetHandle = uint32;

	static constexpr uint32 k_nInvalidRhiHandle = 0;

	// Pipeline state builder: the caller assembles state piecewise and builds
	// one handle at the end.
	//
	// CAPACITY, not policy: the number of builders a run may hold open is a
	// renderer tunable (render.yaml "rhi.maxPipelineBuilderCount") and is clamped
	// to this documented ceiling so the handle arithmetic stays well-defined.
	static constexpr uint32 k_nMaxPipelineBuilderCount = 16;

	// CAPACITY, not policy: a graphics pipeline's vertex attribute table is a
	// fixed array in RhiGraphicsPipelineState, so this one cannot be configured
	// per run; it is the most attributes an engine pipeline has ever needed.
	static constexpr uint32 k_nMaxPipelineVertexAttributeCount = 8;

	// Byte size of one recorded per-draw constant block. The engine has no push
	// constants: a draw carries its own constants in a uniform buffer, bound with
	// a dynamic offset, and this is the range one binding covers (it must match
	// ShaderBindings::k_nDrawConstantBufferByteSize).
	static constexpr uint32 k_nMaxDrawConstantByteCount = 256;

	// CAPACITY, not policy: one recorded command is a fixed-size POD value, and
	// the number a frame may record is the renderer's business (render.yaml
	// "rhi.maxRecordedCommands"), clamped to this documented ceiling.
	static constexpr uint32 k_nMaxRecordedCommandCount = 4096;

	// The most views one MULTIVIEW render target of this engine may have. The
	// device may offer fewer; a target that asks for more is refused by name.
	static constexpr uint32 k_nMaxRenderTargetViewCount = 8;

	// Function name an entry point of a compiled shader may have. HLSL shaders
	// name their stages (PassVertex / PassFragment), so the name a shader was
	// compiled from travels with it and ends up in the pipeline stage.
	static constexpr uint32 k_nMaxShaderEntryPointNameLength = 64;

	enum class RhiShaderStage : int32
	{
		Vertex = 0,
		Fragment = 1,
	};

	enum class RhiPrimitiveTopology : int32
	{
		TriangleList = 0,
		TriangleStrip = 1,
		LineList = 2,
		PointList = 3,
	};

	// Which faces a rasterizer throws away. A closed 3D shape needs its back
	// faces culled; 2D content drawn on a plane usually turns culling off.
	enum class RhiCullMode : int32
	{
		None = 0,
		Front = 1,
		Back = 2,
	};

	// Depth comparison a pipeline applies when depth testing is on.
	enum class RhiCompareOperation : int32
	{
		Never = 0,
		Less = 1,
		Equal = 2,
		LessOrEqual = 3,
		Greater = 4,
		NotEqual = 5,
		GreaterOrEqual = 6,
		Always = 7,
	};

	enum class RhiCommandType : uint32
	{
		None = 0,
		BeginRenderPass = 1,
		EndRenderPass = 2,
		SetViewport = 3,
		SetScissor = 4,
		BindPipeline = 5,
		BindVertexBuffer = 6,
		SetDrawConstants = 7,
		Draw = 8,
		BindIndexBuffer = 9,
		DrawIndexed = 10,

		// The MATERIAL block of the draws that follow - what the draw is made of,
		// as opposed to SetDrawConstants, which is where it is. It is a command of
		// its own because material data is not per-draw data: two draws of one
		// material carry the same block, and the engine gives each of them its own
		// slot in the frame's material buffer, addressed by a dynamic offset.
		SetMaterialConstants = 11,

		// WHERE the render pass the next BeginRenderPass opens draws into. The
		// engine's frames used to have exactly one target - the window - and this
		// is what makes an OFFSCREEN target possible at all: handle 0 means the
		// back buffer, any other value is the RhiRenderTargetHandle a pipeline
		// created, and fValue[0..3] is the colour that pass clears to. A frame
		// that records no SetRenderTarget draws into the back buffer exactly as
		// it always did.
		SetRenderTarget = 12,
	};

	// -------------------------------------------------------------------------
	// RhiFrameCamera
	// -------------------------------------------------------------------------
	// The camera a frame is rendered from, as the render pipeline handed it over.
	// The backend writes it into the engine's camera uniform buffer (binding 0 of
	// the engine descriptor set), so every shader reads the camera the pipeline
	// chose without the pipeline having to manage a buffer.
	//
	// Every matrix is column-major, right-handed, with Vulkan clip space (X
	// right, Y down, depth 0..1) - what a Camera computes.
	// -------------------------------------------------------------------------
	struct RhiFrameCamera
	{
		float m4ViewProjection[16] = {};
		float m4View[16] = {};
		float m4Projection[16] = {};
		float m4CameraToWorld[16] = {};

		// World position of the camera (the last column of m4CameraToWorld, kept
		// separate because a shader reads it as a vector).
		float fPosition[3] = {};

		// Lens the camera was configured with: aperture as an f-number and the
		// distance it is focused at. 0 means "no depth of field information".
		float fAperture = 0.0f;
		float fFocusDistance = 0.0f;
		float fNearClipPlane = 0.0f;
		float fFarClipPlane = 0.0f;

		// True once a pipeline handed a camera over for this frame.
		bool bIsSet = false;
	};

	// One vertex input element of a graphics pipeline.
	struct RhiVertexAttribute
	{
		int32 nShaderLocation = 0;
		uint32 uComponentCount = 2;   // 1..4 floats.
		uint32 uByteOffset = 0;
	};

	// Buffer creation request.
	// What a buffer holds: the vertex data a draw reads, or the indices that
	// pick vertices out of it.
	enum class RhiBufferUsage : int32
	{
		Vertex = 0,
		Index = 1,
	};

	struct RhiBufferDescriptor
	{
		uint32 uByteSize = 0;
		RhiBufferUsage eUsage = RhiBufferUsage::Vertex;
		// Dynamic buffers stay host visible and are written directly;
		// non-dynamic buffers live in device-local memory and are filled
		// through a staging copy.
		bool bIsDynamic = false;
	};

	// Texture creation request (RGBA8 pixels).
	struct RhiTextureDescriptor
	{
		uint32 uWidth = 0;
		uint32 uHeight = 0;
	};

	// Which attachment of a render target a caller wants the bindless slot of.
	enum class RhiRenderTargetAttachment : int32
	{
		Color = 0,
		Depth = 1,
	};

	// -------------------------------------------------------------------------
	// RhiRenderTargetDescriptor
	// -------------------------------------------------------------------------
	// An OFFSCREEN render target: a colour image and (optionally) a depth image
	// the engine renders a pass INTO and a shader reads back as a bindless
	// texture. It is what a shadow map, a depth texture and a post-processing
	// chain all need, and it is the only way a frame's pixels exist somewhere
	// other than the window.
	//
	// The colour attachment uses the swapchain's colour format and the depth
	// attachment its depth format, so a pipeline built for the window is
	// COMPATIBLE with a target's render pass and needs no second pipeline. The
	// attachments end in the layout a shader samples them in, so a target is
	// read after the pass that wrote it, with no explicit transition.
	//
	// MULTIVIEW is a VIEW COUNT. With uViewCount > 1 the target's attachments are
	// ARRAYS of that many layers and the render pass a pass on it opens carries
	// the view mask that addresses them all, so ONE pass writes the same geometry
	// into every view - which is what a stereo pair, a cubemap or a set of
	// cascades is. A multiview target is drawn by a pipeline built with the SAME
	// view count (RhiGraphicsPipelineState::uViewCount): the view mask is part of
	// render pass compatibility, so a single-view pipeline cannot be bound in a
	// multiview pass.
	// -------------------------------------------------------------------------
	struct RhiRenderTargetDescriptor
	{
		uint32 uWidth = 0;
		uint32 uHeight = 0;

		// Views the target's attachments have. 1 is an ordinary single-view
		// target; more than 1 makes the pass that draws it a MULTIVIEW pass.
		uint32 uViewCount = 1;

		// A target always has a colour attachment; bHasColor exists so a DUAL
		// request reads as "what this target is made of" rather than as a switch
		// that turns a target into something else.
		bool bHasColor = true;

		// True when the target owns a depth attachment. A SHADOW MAP is a target
		// whose depth attachment is the map and whose colour attachment is the
		// scratch the pass clears; a depth texture is read from the same place.
		bool bHasDepth = true;
	};

	// Everything needed to create one graphics pipeline. The render pass and
	// the descriptor set layout come from the backend (they belong to the
	// swapchain and to the bindless descriptor set), so a pipeline request only
	// describes the programmable and fixed-function state.
	struct RhiGraphicsPipelineState
	{
		RhiShaderHandle uVertexShader = k_nInvalidRhiHandle;
		RhiShaderHandle uFragmentShader = k_nInvalidRhiHandle;

		uint32 uVertexStride = 0;
		RhiVertexAttribute VertexAttributes[k_nMaxPipelineVertexAttributeCount];
		uint32 uVertexAttributeCount = 0;

		RhiPrimitiveTopology eTopology = RhiPrimitiveTopology::TriangleList;

		// Which faces to throw away before rasterizing.
		RhiCullMode eCullMode = RhiCullMode::None;

		// Depth test: off by default, because a pipeline that draws one flat
		// thing after another does not need it. A 3D scene turns it on and
		// writes depth so nearer surfaces hide farther ones.
		bool bDepthTestEnabled = false;
		bool bDepthWriteEnabled = false;
		RhiCompareOperation eDepthCompare = RhiCompareOperation::LessOrEqual;

		// Alpha blending (src alpha / one minus src alpha) - the 2D default.
		bool bBlendEnabled = true;

		// Views the render pass this pipeline is built for has to address. 1 is
		// every pipeline that draws into the window or into a single-view target;
		// more than 1 builds the pipeline against the MULTIVIEW render pass of
		// that view count, which is the only pass it may then be bound in.
		uint32 uViewCount = 1;
	};

	// One recorded command of a frame. A tagged value with a fixed payload, so
	// recording never allocates and playback is a plain switch.
	struct RhiCommand
	{
		RhiCommandType eType = RhiCommandType::None;

		// Resource the command addresses (pipeline or buffer handle).
		uint32 uResourceHandle = 0;

		// Scalar operands; the meaning depends on eType:
		//   SetScissor      -> uValueA = x, uValueB = y, uValueC = width, uValueD = height
		//   Draw            -> uValueA = vertex count, uValueB = first vertex
		//   DrawIndexed     -> uValueA = index count, uValueB = first index, uValueC = first vertex
		//   SetDrawConstants-> uValueA = byte count
		uint32 uValueA = 0;
		uint32 uValueB = 0;
		uint32 uValueC = 0;
		uint32 uValueD = 0;

		// Floating operands; the meaning depends on eType:
		//   SetViewport     -> fValue[0..3] = x, y, width, height
		float fValue[4] = {};

		// The per-draw constant block (SetDrawConstants only), which the backend
		// copies into the frame's draw-constant buffer.
		uint8 DrawConstantBytes[k_nMaxDrawConstantByteCount] = {};
	};
}
