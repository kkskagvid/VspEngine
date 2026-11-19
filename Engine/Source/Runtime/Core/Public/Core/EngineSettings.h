#pragma once

#include "Core/Core.h"
#include "Core/String/VspString.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// EngineSettings
	// -------------------------------------------------------------------------
	// The TYPED view of Resource/engine.yaml. Every business value the native
	// runtime needs is declared here and READ from the file - there is no
	// built-in default in this header or in the code that uses it. Load()
	// validates every required key and reports the missing ones; the host
	// refuses to initialize when it returns false.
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
		VspString sTitle;
		VspString sClassNameSuffix;
		uint32 uWidth = 0;
		uint32 uHeight = 0;
	};

	struct GraphicsSettings
	{
		VspString sBackend;
		VspString sEngineName;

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

		VspString sColliderDefaultShape;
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

		VspString sFileExtension;
		VspString sCrashFileSuffix;
		VspString sTimeStampFormat;
	};

	// The SCRIPT BACKEND's settings: the .NET host layout and the managed
	// bootstrap contract. The YAML section key is still "scripting" (renaming a
	// configuration key would break existing engine.yaml files), but the C++
	// type and member are named after the layer they configure.
	struct ScriptBackendSettings
	{
		VspString sHostDirectoryName;
		VspString sNetHostLibraryFileName;
		VspString sBootstrapTypeName;
		VspString sBootstrapMethodName;
		uint32 uBridgeFunctionCount = 0;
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

	class RUNTIME_API EngineSettings
	{
	public:
		// The process-wide settings (loaded once by EngineHost).
		static EngineSettings& Get();

		// Reads engine.yaml (already loaded into Config) and validates every
		// required key. False names what is missing; the host refuses to run.
		bool Load(const VspString& sFileName, VspString& outErrorText);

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

	private:
		friend class EngineServices;
		EngineSettings() = default;

		bool m_bIsLoaded = false;
	};
}