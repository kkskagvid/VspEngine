#pragma once

#include "Core/Core.h"
#include "Core/Templates/ArrayList.h"
#include "RHI/RhiTypes.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// RenderCore
	// -------------------------------------------------------------------------
	// The frame command list of the wrapped graphics API. The managed render
	// pipeline records one frame per engine frame through the NativeExports
	// (DllImport("EngineHost")); the active graphics backend plays the recorded
	// commands back while it records the swapchain command buffer.
	//
	// One frame = BeginFrame -> SetClearColor -> commands -> EndFrame. The
	// backend only trusts a frame that was opened and closed in order and falls
	// back to a default clear otherwise, so a broken pipeline cannot wedge the
	// window.
	//
	// All functions are plain data operations on the command array; nothing
	// throws and nothing allocates outside it.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList member: header-only template.
	class RUNTIME_API RenderCore
	{
	public:
		// Frame background clear color (RGBA).
		struct FrameClearColor
		{
			float fColorR = 0.06f;
			float fColorG = 0.06f;
			float fColorB = 0.10f;
			float fColorA = 1.0f;
		};

		static RenderCore& Get();

		// -------- Frame lifetime --------
		// Opens a new frame: the previous frame's commands are discarded.
		void BeginFrame();

		// Closes the frame; the backend may now play the command list back.
		void EndFrame();

		// Discards the recorded commands without closing the frame.
		void ResetCommands();

		// True when the current frame was opened and closed in order.
		bool IsFrameValid() const { return m_bFrameBegun && m_bFrameEnded; }

		// True while a frame is open (commands recorded so far belong to it).
		bool IsFrameOpen() const { return m_bFrameBegun && !m_bFrameEnded; }

		const FrameClearColor& GetClearColor() const { return m_ClearColor; }
		void SetClearColor(float fColorR, float fColorG, float fColorB, float fColorA);

		// -------- Camera --------
		// The camera the frame is rendered from. Like the clear color this is
		// frame state rather than a command: the render pipeline sets it while it
		// records, and the backend reads it when it fills the camera uniform
		// buffer. A frame nobody set a camera for keeps the previous one (and the
		// backend's default before that).
		const RhiFrameCamera& GetFrameCamera() const { return m_FrameCamera; }
		void SetFrameCamera(const RhiFrameCamera& frameCamera) { m_FrameCamera = frameCamera; }

		// -------- The frame's light --------
		// The light every draw of the frame is lit by: xyz is the direction the
		// light TRAVELS and w its intensity. Like the camera it is FRAME state
		// rather than a command: the backend writes it into the engine's VspLighting
		// block, so two draws of one frame cannot be lit differently and a pipeline
		// never hands a light to a draw. The four floats are laid out exactly as a
		// shader's "float4" reads them.
		const float* GetFrameLightDirection() const { return m_fFrameLightDirection; }
		void SetFrameLightDirection(float fLightX, float fLightY, float fLightZ, float fLightW)
		{
			m_fFrameLightDirection[0] = fLightX;
			m_fFrameLightDirection[1] = fLightY;
			m_fFrameLightDirection[2] = fLightZ;
			m_fFrameLightDirection[3] = fLightW;
		}

		// The COLOUR of that light, linear RGB: the direction row says which way
		// the light travels and how strong it is, this row says what colour it is.
		// The backend writes the two as the first two float4 rows of the VspLighting
		// block, so a shader that declares LightDirection and LightColor reads both.
		// White until a scene's light says otherwise.
		const float* GetFrameLightColor() const { return m_fFrameLightColor; }
		void SetFrameLightColor(float fColorRed, float fColorGreen, float fColorBlue)
		{
			m_fFrameLightColor[0] = fColorRed;
			m_fFrameLightColor[1] = fColorGreen;
			m_fFrameLightColor[2] = fColorBlue;
			m_fFrameLightColor[3] = 0.0f;
		}

		// -------- The frame's shadow matrices --------
		// A light-space view-projection the engine fits to the frame's camera: the
		// light looks along the direction it TRAVELS, the box is centred on the
		// camera and is as deep as the camera's far plane. It is what the fixed block
		// a shader declares as CONSTANT_BUFFER(Shadow) holds, so a shader can put a
		// world position into the light's space.
		//
		// What this is NOT: a shadow MAP. Rendering a depth target from the light and
		// sampling it in the draws is a pass of its own (a render target, a depth-only
		// pipeline, a comparison sampler) and does not exist yet; the matrices here
		// are the transform that pass would use, and filling the block is what makes
		// a shader able to declare it today.
		//
		// The frame's SHADOW DISTANCE: how far from the camera a shadow is still
		// worth rendering, in world units. 0 means "the camera's far plane", which
		// is the widest box the light can be fitted to and therefore the blurriest.
		//
		// A shadow map spends its texels on the box it covers: fitting a 1024-texel
		// map to a 400-unit box is 0.4 units per texel, which is a shadow too coarse
		// to read. A game that wants a readable shadow sets this to the distance it
		// cares about (Unity's ShadowDistance is the same idea) and the box, the texel
		// density and the bias all follow from it.
		float GetFrameShadowDistance() const { return m_fFrameShadowDistance; }
		void SetFrameShadowDistance(float fShadowDistance) { m_fFrameShadowDistance = fShadowDistance; }

		// False when the frame has no camera yet; the out matrices are then untouched.
		// fShadowDistance above 1 tightens the box to that radius; 0 keeps the
		// camera's far plane.
		// pOutLightDepthRange, when given, receives how deep the light's box is in
		// WORLD units (twice the radius). A bias is a distance, and the depth a map
		// stores is that distance divided by this range - so a caller that wants to
		// bias by a fixed number of world units divides by what comes back here
		// instead of guessing.
		static bool BuildLightSpaceMatrices(
			const RhiFrameCamera& frameCamera,
			const float* pFrameLightDirection,
			float outLightViewMatrix[16],
			float outLightViewProjectionMatrix[16],
			float fShadowDistance = 0.0f,
			float* pOutLightDepthRange = nullptr);

		// Runs the arithmetic of those matrices - no device, no frame, no pixels - and
		// fills pOutUtf8 with one PASS/FAIL line per check plus a summary. Returns the
		// number of FAILED checks, or -1 when the report did not fit its buffer.
		static int32 RunShadowSelfTest(char* pOutUtf8, int32 nCapacityBytes);

		// -------- The frame's shadow map --------
		// The render target a frame's shadow pass drew the casters' depth into, or
		// 0. It is FRAME state rather than a command for the same reason the camera
		// is: the engine is what hands the map to the shaders, through the
		// VspShadow block every draw of the frame already reads, so a pipeline
		// renders the map once and every receiving draw sees it.
		RhiRenderTargetHandle GetFrameShadowMap() const { return m_uFrameShadowMap; }
		void SetFrameShadowMap(RhiRenderTargetHandle uShadowMap) { m_uFrameShadowMap = uShadowMap; }

		// -------- Command recording --------
		// WHERE the render pass the next BeginRenderPass opens draws into, and the
		// colour it clears to. Handle 0 (the default) is the back buffer.
		void SetRenderTarget(
			RhiRenderTargetHandle uRenderTarget,
			float fClearR = 0.0f,
			float fClearG = 0.0f,
			float fClearB = 0.0f,
			float fClearA = 1.0f);

		void BeginRenderPass();
		void EndRenderPass();
		void SetViewport(float fX, float fY, float fWidth, float fHeight);
		void SetScissor(int32 nX, int32 nY, uint32 uWidth, uint32 uHeight);
		void BindPipeline(RhiPipelineHandle uPipeline);
		void BindVertexBuffer(RhiBufferHandle uVertexBuffer);
		void BindIndexBuffer(RhiBufferHandle uIndexBuffer);

		// Sets the constant block of the draw(s) that follow. The engine has no
		// push constants: the backend copies the block into the frame's
		// draw-constant buffer and binds it with the dynamic offset of THIS
		// command, so every draw reads its own block.
		// Forgets the batcher's idea of what is bound: called wherever the BACKEND
		// resets its own binding, so the batcher never skips a change the backend
		// would need.
		void InvalidateBoundState();

		void SetDrawConstants(const void* pData, uint32 uByteCount);

		// Sets the MATERIAL block of the draw(s) that follow: what the draw is made
		// of. It is recorded and uploaded exactly like the per-draw block and bound
		// through the same dynamic-offset scheme, but on the material binding - so a
		// shader reads its material from the engine's VspPerMaterial block instead of
		// from the block that carries the draw's own transform.
		void SetMaterialConstants(const void* pData, uint32 uByteCount);
		void Draw(uint32 uVertexCount, uint32 uFirstVertex);
		void DrawIndexed(uint32 uIndexCount, uint32 uFirstIndex, uint32 uFirstVertex);

		const ArrayList<RhiCommand>& GetCommands() const { return m_Commands; }

		// Number of per-draw blocks the frame sets so far. The backend sizes (and
		// bounds) the buffer it copies them into with it.
		uint32 GetDrawConstantCount() const { return m_uDrawConstantCount; }

		// Number of material blocks the frame sets so far; the backend sizes (and
		// bounds) the buffer it copies them into with it.
		uint32 GetMaterialConstantCount() const { return m_uMaterialConstantCount; }

		// -------- What the batcher saved --------
		// The render batcher is the rule that a command saying what the engine is
		// ALREADY doing is not worth recording: the same pipeline, vertex or index
		// buffer bound twice in a row, and a material block whose bytes are already
		// resident in the slot the draws are reading. The first two keep the
		// recorded list short; the third is what keeps material data in video memory
		// instead of uploading the same bytes again.
		//
		// The numbers are cumulative for the run and are what a frame loop reports,
		// so "the batcher is on" is a measurement rather than a claim.
		uint32 GetSkippedStateChangeCount() const { return m_uSkippedStateChangeCount; }
		uint32 GetReusedMaterialBlockCount() const { return m_uReusedMaterialBlockCount; }

	private:
		// The registry in Core/EngineServices.h owns this service's storage and
		// lifetime, so it has to be able to construct it.
		friend class EngineServices;

		// Reads its policy once, on first use: the frame CLEAR COLOUR and the
		// default SHADOW DISTANCE come from Core/EngineSettings (engine.yaml
		// render section), and the command / draw-block limits come from
		// Resource/render.yaml. No value is spelled in this class.
		RenderCore();

		// Appends one command, dropping it (with a single warning) once the
		// frame reached its configured command limit.
		RhiCommand& AddCommand(RhiCommandType eType);

		bool m_bFrameBegun = false;
		bool m_bFrameEnded = false;
		bool m_bCommandLimitReported = false;
		bool m_bDrawConstantLimitReported = false;
		bool m_bMaterialConstantLimitReported = false;
		uint32 m_uDrawConstantCount = 0;
		uint32 m_uMaterialConstantCount = 0;
		FrameClearColor m_ClearColor;
		RhiFrameCamera m_FrameCamera;

		// The shadow map the frame's draws read, or 0 when the frame has none.
		RhiRenderTargetHandle m_uFrameShadowMap = 0;

		// How far from the camera shadows are drawn. 0 = the camera's far plane.
		float m_fFrameShadowDistance = 0.0f;

		// Straight down, at full intensity, until a frame says otherwise: the light
		// a scene is lit by when nothing has described one.
		float m_fFrameLightDirection[4] = { 0.0f, -1.0f, 0.0f, 1.0f };

		// Linear RGB, alpha unused. White until a frame's light is given a colour.
		float m_fFrameLightColor[4] = { 1.0f, 1.0f, 1.0f, 0.0f };

		// What the batcher skipped, and the state it compares against. The three
		// handles are invalidated wherever the backend's own binding is reset
		// (a render pass boundary and a new frame), because a number that is still
		// recorded but no longer BOUND would make the batcher skip a real change.
		uint32 m_uSkippedStateChangeCount = 0;
		uint32 m_uReusedMaterialBlockCount = 0;
		RhiPipelineHandle m_uCurrentPipeline = 0;
		RhiBufferHandle m_uCurrentVertexBuffer = 0;
		RhiBufferHandle m_uCurrentIndexBuffer = 0;
		bool m_bHasCurrentPipeline = false;
		bool m_bHasCurrentVertexBuffer = false;
		bool m_bHasCurrentIndexBuffer = false;

		// The material block the frame's draws are reading: its slot was written by
		// the last SetMaterialConstants, so an identical block needs no command at
		// all - the draws simply keep reading the slot they already have.
		uint8 m_CurrentMaterialBytes[k_nMaxDrawConstantByteCount] = {};
		uint32 m_uCurrentMaterialByteCount = 0;
		bool m_bHasCurrentMaterial = false;

		ArrayList<RhiCommand> m_Commands;

		// Receives commands recorded past the configured command limit so an
		// over-long frame degrades instead of corrupting the list.
		RhiCommand m_DiscardedCommand;

		// Render policy read from render.yaml: the command ceiling a frame may
		// record, and the per-draw/material block slots a frame may set (the
		// engine's documented capacities are the upper bounds).
		uint32 m_uMaxRecordedCommandCount = 0;
		uint32 m_uMaxDrawConstantBufferCount = 0;
	};
#pragma warning(pop)
}
