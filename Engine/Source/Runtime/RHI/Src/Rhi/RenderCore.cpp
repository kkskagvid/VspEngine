#include "Core/RuntimePCH.h"

#include <cmath>
#include <cstring>

#include "Core/EngineServices.h"
#include "Core/EngineSettings.h"
#include "Core/Logging/Log.h"
#include "RHI/RenderCore.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"
#include "RHI/ShaderBindings.h"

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
	// Construction: the frame's policy comes from the configuration files
	// -------------------------------------------------------------------------
	// The CLEAR COLOUR and the default SHADOW DISTANCE are engine settings
	// (engine.yaml, loaded by the host); the command and block-slot limits are
	// render policy (render.yaml). The CAPACITIES in RhiTypes.h / ShaderBindings.h
	// are upper bounds documented with the arrays they size, so a configured
	// value can never make a handle or an offset illegal.
	RenderCore::RenderCore()
	{
		// engine.yaml and the subsystem documents were validated by the host
		// before any renderer exists: EngineSettings is the typed store, and a
		// false IsLoaded/bIsValidated here means this service was reached before
		// that validation, which is reported rather than papered over with built-in
		// values or zero limits.
		EngineSettings& settings = EngineSettings::Get();
		if (!settings.IsLoaded() || !settings.Subsystem.bIsValidated)
		{
			LOG_ERROR(kLogTag,
				"EngineSettings or the validated subsystem documents are not loaded; the frame's render policy, clear colour and shadow distance are unset.");
			return;
		}

		// Render policy is the typed view of Resource/render.yaml; this constructor
		// does not read the document (it was parsed and validated once at startup).
		// The RHI capacities in RhiTypes.h / ShaderBindings.h are upper bounds, so
		// the configured value is clamped to them rather than trusted blindly.
		const RenderLimits& limits = settings.Subsystem.Render;
		m_uMaxRecordedCommandCount = (limits.uMaxRecordedCommands < k_nMaxRecordedCommandCount)
			? limits.uMaxRecordedCommands
			: k_nMaxRecordedCommandCount;
		if (m_uMaxRecordedCommandCount == 0)
		{
			// Unreachable after validation (a zero limit is refused at startup); kept
			// as the guard for a caller that constructs this service without the host.
			LOG_ERROR(kLogTag,
				"The validated render policy has no command limit (rhi.maxRecordedCommands); a frame cannot record commands.");
		}

		m_uMaxDrawConstantBufferCount = (limits.uMaxDrawConstantBufferCount < ShaderBindings::k_nMaxDrawConstantBufferCount)
			? limits.uMaxDrawConstantBufferCount
			: ShaderBindings::k_nMaxDrawConstantBufferCount;
		if (m_uMaxDrawConstantBufferCount == 0)
		{
			LOG_ERROR(kLogTag,
				"The validated render policy has no draw-block limit (rhi.maxDrawConstantBufferCount); a frame cannot set constants.");
		}

		m_ClearColor.fColorR = settings.Render.fClearColorR;
		m_ClearColor.fColorG = settings.Render.fClearColorG;
		m_ClearColor.fColorB = settings.Render.fClearColorB;
		m_ClearColor.fColorA = settings.Render.fClearColorA;
		m_fFrameShadowDistance = settings.Render.fShadowDistance;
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
		m_bMaterialConstantLimitReported = false;
		m_uDrawConstantCount = 0;
		m_uMaterialConstantCount = 0;
		m_bHasCurrentMaterial = false;
		m_uCurrentMaterialByteCount = 0;

		// A frame starts with no shadow map. Unlike the camera - which a frame
		// that says nothing about keeps - a map is a RESOURCE HANDLE, and a handle
		// that outlived the target it named would be read as whatever took that
		// slot. A frame that renders no shadow pass simply has no shadow map.
		m_uFrameShadowMap = 0;

		InvalidateBoundState();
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
		m_bMaterialConstantLimitReported = false;
		m_uDrawConstantCount = 0;
		m_uMaterialConstantCount = 0;
		m_bHasCurrentMaterial = false;
		m_uCurrentMaterialByteCount = 0;
		InvalidateBoundState();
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
		if (m_Commands.GetSize() >= m_uMaxRecordedCommandCount)
		{
			if (!m_bCommandLimitReported)
			{
				LOG_WARNING(kLogTag, "Frame command limit ({}) reached; further commands are dropped.",
					m_uMaxRecordedCommandCount);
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

	void RenderCore::InvalidateBoundState()
	{
		m_bHasCurrentPipeline = false;
		m_bHasCurrentVertexBuffer = false;
		m_bHasCurrentIndexBuffer = false;
	}

	void RenderCore::SetRenderTarget(RhiRenderTargetHandle uRenderTarget, float fClearR, float fClearG, float fClearB, float fClearA)
	{
		// WHERE the next pass draws, and what it clears to. Handle 0 is the back
		// buffer, so a pipeline that never calls this records exactly the frame it
		// always did; any other handle is a target the pipeline created, and the
		// clear colour travels WITH the command because two passes of one frame
		// can clear to different colours - the frame's own clear colour is the
		// window's and stays the window's.
		RhiCommand& command = AddCommand(RhiCommandType::SetRenderTarget);
		command.uResourceHandle = uRenderTarget;
		command.fValue[0] = fClearR;
		command.fValue[1] = fClearG;
		command.fValue[2] = fClearB;
		command.fValue[3] = fClearA;
	}

	void RenderCore::BeginRenderPass()
	{
		AddCommand(RhiCommandType::BeginRenderPass);

		// A render pass resets the backend's bindings, so what the batcher thought
		// was bound says nothing about what the next pass will find.
		InvalidateBoundState();
	}

	void RenderCore::EndRenderPass()
	{
		AddCommand(RhiCommandType::EndRenderPass);
		InvalidateBoundState();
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
		// The render batcher: binding what is already bound is not a state change,
		// so it is not recorded. This is the "same shader never switches state"
		// half of it - the recorded list stays shorter and the backend has less to
		// replay, without the frame meaning anything different.
		if (m_bHasCurrentPipeline && m_uCurrentPipeline == uPipeline)
		{
			++m_uSkippedStateChangeCount;
			return;
		}

		RhiCommand& command = AddCommand(RhiCommandType::BindPipeline);
		command.uResourceHandle = uPipeline;

		m_uCurrentPipeline = uPipeline;
		m_bHasCurrentPipeline = true;
	}

	void RenderCore::BindVertexBuffer(RhiBufferHandle uVertexBuffer)
	{
		if (m_bHasCurrentVertexBuffer && m_uCurrentVertexBuffer == uVertexBuffer)
		{
			++m_uSkippedStateChangeCount;
			return;
		}

		RhiCommand& command = AddCommand(RhiCommandType::BindVertexBuffer);
		command.uResourceHandle = uVertexBuffer;

		m_uCurrentVertexBuffer = uVertexBuffer;
		m_bHasCurrentVertexBuffer = true;
	}

	void RenderCore::BindIndexBuffer(RhiBufferHandle uIndexBuffer)
	{
		if (m_bHasCurrentIndexBuffer && m_uCurrentIndexBuffer == uIndexBuffer)
		{
			++m_uSkippedStateChangeCount;
			return;
		}

		RhiCommand& command = AddCommand(RhiCommandType::BindIndexBuffer);
		command.uResourceHandle = uIndexBuffer;

		m_uCurrentIndexBuffer = uIndexBuffer;
		m_bHasCurrentIndexBuffer = true;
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
		if (m_uDrawConstantCount >= m_uMaxDrawConstantBufferCount)
		{
			if (!m_bDrawConstantLimitReported)
			{
				LOG_ERROR(kLogTag, "Frame constant-block limit ({}) reached; the block of this draw is not set.",
					m_uMaxDrawConstantBufferCount);
				m_bDrawConstantLimitReported = true;
			}
			return;
		}

		RhiCommand& command = AddCommand(RhiCommandType::SetDrawConstants);
		command.uValueA = uByteCount;
		memcpy(command.DrawConstantBytes, pData, uByteCount);
		++m_uDrawConstantCount;
	}

	void RenderCore::SetMaterialConstants(const void* pData, uint32 uByteCount)
	{
		if (uByteCount == 0 || pData == nullptr)
		{
			LOG_WARNING(kLogTag, "SetMaterialConstants called with no data; the command is ignored.");
			return;
		}
		if (uByteCount > k_nMaxDrawConstantByteCount)
		{
			LOG_ERROR(kLogTag, "A material block of {} bytes exceeds the {} byte range the engine binds.",
				uByteCount, k_nMaxDrawConstantByteCount);
			return;
		}
		// The render batcher's material half, and the reason the material block was
		// split away from the per-draw block: if the draws are ALREADY reading these
		// exact bytes, they can keep reading the slot they have. No command is
		// recorded and no byte is uploaded, so the data stays resident in video
		// memory instead of being copied again for a draw that shares it.
		if (m_bHasCurrentMaterial && m_uCurrentMaterialByteCount == uByteCount &&
			memcmp(m_CurrentMaterialBytes, pData, uByteCount) == 0)
		{
			++m_uReusedMaterialBlockCount;
			return;
		}

		if (m_uMaterialConstantCount >= m_uMaxDrawConstantBufferCount)
		{
			if (!m_bMaterialConstantLimitReported)
			{
				LOG_ERROR(kLogTag, "Frame material-block limit ({}) reached; the material of this draw is not set.",
					m_uMaxDrawConstantBufferCount);
				m_bMaterialConstantLimitReported = true;
			}
			return;
		}

		RhiCommand& command = AddCommand(RhiCommandType::SetMaterialConstants);
		command.uValueA = uByteCount;
		memcpy(command.DrawConstantBytes, pData, uByteCount);
		++m_uMaterialConstantCount;

		// What the draws of this frame read from now on, for the next material that
		// asks whether it has to be uploaded at all.
		memcpy(m_CurrentMaterialBytes, pData, uByteCount);
		m_uCurrentMaterialByteCount = uByteCount;
		m_bHasCurrentMaterial = true;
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

	// -------------------------------------------------------------------------
	// The frame's shadow matrices
	// -------------------------------------------------------------------------
	// A 16-float matrix is COLUMN major, which is how every matrix the engine hands
	// a shader is laid out: element (row, column) lives at [column * 4 + row].
	namespace
	{
		void SetIdentityMatrix(float outMatrix[16])
		{
			for (uint32 uElementIndex = 0u; uElementIndex < 16u; ++uElementIndex)
			{
				outMatrix[uElementIndex] = 0.0f;
			}
			outMatrix[0] = 1.0f;
			outMatrix[5] = 1.0f;
			outMatrix[10] = 1.0f;
			outMatrix[15] = 1.0f;
		}

		// outMatrix = left * right, both column major.
		void MultiplyMatrix(const float left[16], const float right[16], float outMatrix[16])
		{
			float product[16] = {};
			for (uint32 uColumn = 0u; uColumn < 4u; ++uColumn)
			{
				for (uint32 uRow = 0u; uRow < 4u; ++uRow)
				{
					float fSum = 0.0f;
					for (uint32 uIndex = 0u; uIndex < 4u; ++uIndex)
					{
						fSum += left[(uIndex * 4u) + uRow] * right[(uColumn * 4u) + uIndex];
					}
					product[(uColumn * 4u) + uRow] = fSum;
				}
			}

			for (uint32 uElementIndex = 0u; uElementIndex < 16u; ++uElementIndex)
			{
				outMatrix[uElementIndex] = product[uElementIndex];
			}
		}

		void TransformPoint(const float matrix[16], const float position[3], float outPosition[3])
		{
			outPosition[0] = (matrix[0] * position[0]) + (matrix[4] * position[1]) + (matrix[8] * position[2]) + matrix[12];
			outPosition[1] = (matrix[1] * position[0]) + (matrix[5] * position[1]) + (matrix[9] * position[2]) + matrix[13];
			outPosition[2] = (matrix[2] * position[0]) + (matrix[6] * position[1]) + (matrix[10] * position[2]) + matrix[14];
		}

		void CrossProduct(const float left[3], const float right[3], float outVector[3])
		{
			outVector[0] = (left[1] * right[2]) - (left[2] * right[1]);
			outVector[1] = (left[2] * right[0]) - (left[0] * right[2]);
			outVector[2] = (left[0] * right[1]) - (left[1] * right[0]);
		}

		float DotProduct(const float left[3], const float right[3])
		{
			return (left[0] * right[0]) + (left[1] * right[1]) + (left[2] * right[2]);
		}

		bool NormalizeVector(float vector[3])
		{
			const float fLength = std::sqrt(DotProduct(vector, vector));
			if (fLength <= 1.0e-6f)
			{
				return false;
			}

			vector[0] /= fLength;
			vector[1] /= fLength;
			vector[2] /= fLength;
			return true;
		}

		bool IsFiniteMatrix(const float matrix[16])
		{
			for (uint32 uElementIndex = 0u; uElementIndex < 16u; ++uElementIndex)
			{
				if (!std::isfinite(matrix[uElementIndex]))
				{
					return false;
				}
			}
			return true;
		}
	}

	bool RenderCore::BuildLightSpaceMatrices(
		const RhiFrameCamera& frameCamera,
		const float* pFrameLightDirection,
		float outLightViewMatrix[16],
		float outLightViewProjectionMatrix[16],
		float fShadowDistance,
		float* pOutLightDepthRange)
	{
		if (!frameCamera.bIsSet || pFrameLightDirection == nullptr)
		{
			// No camera means no scene to fit a box around; the caller keeps whatever
			// it had rather than being handed a matrix built from nothing.
			return false;
		}

		// The light "looks" along the direction it travels, and the box it sees is
		// centred on the camera. It is as deep as the camera's far plane, which is
		// how far the camera itself can see - a tighter fit would need the camera's
		// frustum CORNERS, which is what a shadow pass computes and this is not one.
		float lightAxis[3] = { pFrameLightDirection[0], pFrameLightDirection[1], pFrameLightDirection[2] };
		if (!NormalizeVector(lightAxis))
		{
			// A light with no direction lights nothing; the block stays identity
			// rather than carrying a matrix built from a division by zero.
			SetIdentityMatrix(outLightViewMatrix);
			SetIdentityMatrix(outLightViewProjectionMatrix);
			return true;
		}

		// The box is as deep as the frame SHADOWS: the camera's far plane by default,
		// or the shadow distance a pipeline asked for when it wants a map that
		// resolves what is near instead of smearing it over the whole view.
		float radius = frameCamera.fFarClipPlane;
		if (fShadowDistance > 1.0f)
		{
			radius = (fShadowDistance < radius) ? fShadowDistance : radius;
		}
		if (!(radius > 1.0f) || !std::isfinite(radius))
		{
			// The fallback depth is render policy, not a literal: the typed view of
			// render.yaml that startup validated (shadows.fallbackRadius).
			radius = EngineSettings::Get().Subsystem.Render.fShadowFallbackRadius;
		}

		if (pOutLightDepthRange != nullptr)
		{
			// The box runs from the light to two radii along the direction it
			// travels, so this is the world distance the map's [0, 1] depth covers.
			*pOutLightDepthRange = radius * 2.0f;
		}

		const float center[3] = { frameCamera.fPosition[0], frameCamera.fPosition[1], frameCamera.fPosition[2] };

		// An orthonormal basis for the light's view: forward is the light's travel
		// direction, and the up reference is the world up unless the light IS the
		// world up (a light straight down would otherwise build a degenerate basis).
		const float worldUp[3] = { 0.0f, 1.0f, 0.0f };
		float rightAxis[3] = {};
		CrossProduct(worldUp, lightAxis, rightAxis);
		if (!NormalizeVector(rightAxis))
		{
			const float fallbackUp[3] = { 0.0f, 0.0f, 1.0f };
			CrossProduct(fallbackUp, lightAxis, rightAxis);
			if (!NormalizeVector(rightAxis))
			{
				SetIdentityMatrix(outLightViewMatrix);
				SetIdentityMatrix(outLightViewProjectionMatrix);
				return true;
			}
		}

		float upAxis[3] = {};
		CrossProduct(lightAxis, rightAxis, upAxis);
		NormalizeVector(upAxis);

		// The eye sits one radius BEHIND the centre, so the scene around the camera
		// falls inside the box instead of behind the light.
		const float eye[3] =
		{
			center[0] - (lightAxis[0] * radius),
			center[1] - (lightAxis[1] * radius),
			center[2] - (lightAxis[2] * radius),
		};

		// A right-handed look-at, column major: the axes on the rows, eye dotted in.
		float lightView[16] = {};
		lightView[0] = rightAxis[0];
		lightView[4] = rightAxis[1];
		lightView[8] = rightAxis[2];
		lightView[12] = -DotProduct(rightAxis, eye);
		lightView[1] = upAxis[0];
		lightView[5] = upAxis[1];
		lightView[9] = upAxis[2];
		lightView[13] = -DotProduct(upAxis, eye);
		lightView[2] = lightAxis[0];
		lightView[6] = lightAxis[1];
		lightView[10] = lightAxis[2];
		lightView[14] = -DotProduct(lightAxis, eye);
		lightView[15] = 1.0f;

		// An orthographic box around the light's view: the scene is within +-radius
		// of the centre in the two screen directions, and DEPTH runs from the light
		// itself (view z 0) to two radii along the direction it travels (view z 2r) -
		// the view is built with the light's direction as its z axis, so a point
		// FURTHER along the light is DEEPER. That range maps onto Vulkan's [0, 1]
		// depth, which puts the centre of the box at 0.5.
		float lightProjection[16] = {};
		lightProjection[0] = 1.0f / radius;
		lightProjection[5] = 1.0f / radius;
		lightProjection[10] = 1.0f / (radius * 2.0f);
		lightProjection[15] = 1.0f;

		for (uint32 uElementIndex = 0u; uElementIndex < 16u; ++uElementIndex)
		{
			outLightViewMatrix[uElementIndex] = lightView[uElementIndex];
		}

		MultiplyMatrix(lightProjection, lightView, outLightViewProjectionMatrix);
		return true;
	}

}

