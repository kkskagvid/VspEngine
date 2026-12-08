#pragma once

#include "Core/Core.h"
#include "Core/String/String.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// EngineSettings
	// -------------------------------------------------------------------------
	// The TYPED view of Resource/engine.yaml, plus the typed view of the
	// subsystem documents (render.yaml, ui-native.yaml) validated ONCE by
	// Resource/SubsystemConfig.cpp. Every business value the native runtime
	// needs is declared here and READ from the files - there is no built-in
	// default in this header or in the code that uses it. Load() validates every
	// required engine.yaml key and reports the missing ones;
	// LoadAndValidateSubsystemConfigs() fills Subsystem and reports every missing
	// subsystem key at once. The host refuses to initialize when either fails.
	//
	// The managed modules read the same document through the VspConfig_* C ABI
	// (Interop/Src/ConfigExport.cpp) - one file, one schema, both sides of the
	// boundary.
	//
	// Sections:
	//   window      title, class name suffix, width, height
	//   graphics    backend, engine name, bindless capacity ladder, frames in flight, validation
	//   physics     gravity, fixed step, solver, sleep/contact policy, defaults
	//   camera      projection/lens/clip defaults and clamps
	//   time        frame-delta clamp and frame-rate smoothing
	//   jobs        worker count
	//   logging     which backends, file naming
	//   scripting   .NET host layout and managed bootstrap contract - the YAML
	//               section key keeps its historical name (configuration is out
	//               of the rename's scope), the type is ScriptBackendSettings
	//   render      clear colour and shadow distance
	//   automation  default cursor offsets for scheduled acceptance steps
	// -------------------------------------------------------------------------
	struct WindowSettings
	{
		String sTitle;
		String sClassNameSuffix;
		uint32 uWidth = 0;
		uint32 uHeight = 0;
	};

	struct GraphicsSettings
	{
		String sBackend;
		String sEngineName;

		// The three capacities the bindless texture array may be allocated with,
		// smallest first, and the optional DIAGNOSTIC cap (0 = choose from the
		// device's limits).
		uint32 uBindlessCapacitySmall = 0;
		uint32 uBindlessCapacityMedium = 0;
		uint32 uBindlessCapacityLarge = 0;
		uint32 uBindlessCapacityOverride = 0;

		uint32 uFramesInFlight = 0;
		bool bEnableValidation = false;
	};

	struct PhysicsSettings
	{
		float fGravityX = 0.0f;
		float fGravityY = 0.0f;
		float fGravityZ = 0.0f;

		float fFixedStepSeconds = 0.0f;
		uint32 uSolverIterationCount = 0;
		uint32 uMaxSubstepsPerFrame = 0;
		float fMaximumStepSeconds = 0.0f;

		float fMinimumMass = 0.0f;
		float fDefaultFriction = 0.0f;
		float fDefaultRestitution = 0.0f;

		float fSleepDelaySeconds = 0.0f;
		float fSleepSpeedThreshold = 0.0f;
		float fSleepAngularSpeedThreshold = 0.0f;
		float fBounceSpeedThreshold = 0.0f;
		float fGroundedNormalThreshold = 0.0f;
		float fWakeSpeedThreshold = 0.0f;

		float fMinimumDirectionLength = 0.0f;
		float fMinimumTangentialSpeed = 0.0f;

		bool bAutoSimulation = false;
		float fDefaultMass = 0.0f;
		bool bDefaultUseGravity = false;
		float fDefaultGravityScale = 0.0f;
		float fDefaultLinearDrag = 0.0f;
		float fDefaultAngularDrag = 0.0f;
		bool bDefaultFreezeRotation = false;
		bool bDefaultKinematic = false;

		String sColliderDefaultShape;
		float fColliderHalfExtentX = 0.0f;
		float fColliderHalfExtentY = 0.0f;
		float fColliderHalfExtentZ = 0.0f;
		float fColliderSphereRadius = 0.0f;
		float fColliderFriction = 0.0f;
		float fColliderRestitution = 0.0f;
	};

	struct CameraSettings
	{
		float fFieldOfViewDegrees = 0.0f;
		float fOrthographicSize = 0.0f;
		float fNearClipPlane = 0.0f;
		float fFarClipPlane = 0.0f;

		float fFocalLengthMillimetres = 0.0f;
		float fSensorWidthMillimetres = 0.0f;
		float fSensorHeightMillimetres = 0.0f;
		float fAperture = 0.0f;
		float fFocusDistance = 0.0f;

		float fMinimumFieldOfViewDegrees = 0.0f;
		float fMinimumClipPlaneDistance = 0.0f;
	};

	struct TimeSettings
	{
		float fMaximumDeltaSeconds = 0.0f;
		float fFrameRateSmoothingWeight = 0.0f;
	};

	struct JobsSettings
	{
		uint32 uWorkerCount = 0;
	};

	struct LoggingSettings
	{
		bool bEnableFile = false;
		bool bEnableConsole = false;
		bool bEnableDebug = false;

		String sFileExtension;
		String sCrashFileSuffix;
		String sTimeStampFormat;
	};

	// The SCRIPT BACKEND's settings: the .NET host layout and the managed
	// bootstrap contract. The YAML section key is still "scripting" (renaming a
	// configuration key would break existing engine.yaml files), but the C++
	// type and member are named after the layer they configure.
	struct ScriptBackendSettings
	{
		String sHostDirectoryName;
		String sNetHostLibraryFileName;
		String sBootstrapTypeName;
		String sBootstrapMethodName;
		uint32 uBridgeFunctionCount = 0;

		// The managed bridge's protocol revision (scripting.bridgeProtocolVersion).
		// The host and the managed runtime exchange it at Initialize and refuse a
		// mismatch, so a stale Engine.Managed.dll reports itself instead of being
		// called with a contract it was not built against.
		uint32 uBridgeProtocolVersion = 0;
	};

	struct RenderSettings
	{
		float fClearColorR = 0.0f;
		float fClearColorG = 0.0f;
		float fClearColorB = 0.0f;
		float fClearColorA = 0.0f;
		float fShadowDistance = 0.0f;
	};

	struct AutomationSettings
	{
		uint32 uKeyCursorMilliseconds = 0;
		uint32 uMouseCursorMilliseconds = 0;
		uint32 uResizeCursorMilliseconds = 0;
		uint32 uKeyCursorGapMilliseconds = 0;
		uint32 uMouseCursorGapMilliseconds = 0;
		uint32 uResizeCursorGapMilliseconds = 0;
	};

	// -------------------------------------------------------------------------
	// The subsystem documents: render.yaml and ui-native.yaml
	// -------------------------------------------------------------------------
	// These are the typed values Resource/SubsystemConfig.cpp parses and
	// validates once, during EngineHost_Initialize, before any renderer or UI
	// service is created. They live HERE (Core) rather than next to the validator
	// because the modules that need them - RHI, VulkanRHI, Render, UI - all link
	// Core, while RHI and VulkanRHI must not depend on Resource (Resource
	// depends on RHI; a second edge would be a cycle). One validated read, one
	// typed store, and a missing required key refuses the run instead of leaving
	// a zero limit that silently disables a subsystem.
	//
	// ui.yaml has no native typed copy on purpose: its theme/text/widget values
	// are read by managed code through the configuration ABI. The validator still
	// checks every key that document is required to carry, so a broken ui.yaml is
	// refused at startup rather than answered with zeros on first paint.
	// -------------------------------------------------------------------------

	// The typed view of Resource/render.yaml (the RHI/renderer's own policy).
	// Every limit below is REQUIRED to be present and greater than zero: a
	// zero limit is a renderer that records nothing, so the validator refuses it.
	struct RenderLimits
	{
		// Frame command recording (rhi.*): the number of commands a frame may
		// record and the per-draw/material constant slots it may set.
		uint32 uMaxRecordedCommands = 0;
		uint32 uMaxDrawConstantBufferCount = 0;
		uint32 uMaxPipelineBuilderCount = 0;

		// GPU memory blocks (rhi.gpuAllocator.*): the allocator's block policy.
		uint32 uGpuAllocatorDefaultBlockBytes = 0;
		uint32 uGpuAllocatorMinimumBlockBytes = 0;
		uint32 uGpuAllocatorMaximumAutoBlockBytes = 0;

		// Swapchain buffering (rhi.swapChain.preferredImageCount).
		uint32 uPreferredSwapChainImageCount = 0;

		// Physical-device ranking (rhi.deviceSelection.*). preferredDeviceName is
		// allowed to be empty ("no name preference"); the KEY is still required.
		bool bPreferDiscreteGpu = false;
		String sPreferredDeviceName;

		// The UI renderer's image ceilings (uiRenderer.*).
		uint32 uUiMaxVertexCount = 0;
		uint32 uUiMaxIndexCount = 0;

		// Shadow distance used when a frame's camera gives none (shadows.*).
		float fShadowFallbackRadius = 0.0f;
	};

	// The typed view of Resource/ui-native.yaml (the native UI's metrics and
	// limits). The metrics that may legitimately be zero (paddings, width/height
	// values, the Auto size mode) are presence-checked only; every CAPACITY is
	// required to be greater than zero.
	struct UiLimits
	{
		// -------- layout --------
		float fDefaultPaddingLeft = 0.0f;
		float fDefaultPaddingTop = 0.0f;
		float fDefaultPaddingRight = 0.0f;
		float fDefaultPaddingBottom = 0.0f;
		float fDefaultSpacing = 0.0f;
		uint32 uDefaultWidthMode = 0;
		float fDefaultWidthValue = 0.0f;
		uint32 uDefaultHeightMode = 0;
		float fDefaultHeightValue = 0.0f;
		uint32 uMaxWidgetCount = 0;
		uint32 uLayoutTextPoolByteCount = 0;

		// -------- draw list --------
		uint32 uDrawListMaxCommandCount = 0;
		uint32 uDrawListTextPoolByteCount = 0;

		// -------- immediate-mode command buffer --------
		uint32 uWidgetCommandMaxCommandCount = 0;
		uint32 uWidgetCommandTextPoolByteCount = 0;

		// -------- frame event queues --------
		uint32 uMaxQueuedPointerEventCount = 0;
		uint32 uMaxQueuedEventCount = 0;

		// -------- font --------
		uint32 uFontAtlasSize = 0;
		float fFontMinimumPixelSize = 0.0f;
		float fFontMaximumPixelSize = 0.0f;
	};

	// The two documents together, as the one validated object the rest of the
	// engine reads.
	struct SubsystemConfig
	{
		RenderLimits Render;
		UiLimits Ui;

		// True once LoadAndValidateSubsystemConfigs() accepted every document. A
		// consumer that sees false is reading configuration the host should have
		// refused to start on; it reports that instead of using zero limits.
		bool bIsValidated = false;
	};

	class RUNTIME_API EngineSettings
	{
	public:
		// The process-wide settings (loaded once by EngineHost).
		static EngineSettings& Get();

		// Reads engine.yaml (already loaded into Config) and validates every
		// required key. False names what is missing; the host refuses to run.
		bool Load(const String& sFileName, String& outErrorText);

		bool IsLoaded() const { return m_bIsLoaded; }

		WindowSettings Window;
		GraphicsSettings Graphics;
		PhysicsSettings Physics;
		CameraSettings Camera;
		TimeSettings Time;
		JobsSettings Jobs;
		LoggingSettings Logging;
		ScriptBackendSettings ScriptBackend;
		RenderSettings Render;
		AutomationSettings Automation;

		// Filled by Resource/SubsystemConfig.cpp (LoadAndValidateSubsystemConfigs),
		// NOT by Load(): engine.yaml and the subsystem documents have separate
		// validators because they have separate owners and lifetimes. Valid after a
		// successful LoadAndValidateSubsystemConfigs; the host refuses to run
		// otherwise, so a consumer never sees the zero-initialized struct.
		SubsystemConfig Subsystem;

	private:
		friend class EngineServices;
		EngineSettings() = default;

		bool m_bIsLoaded = false;
	};
}