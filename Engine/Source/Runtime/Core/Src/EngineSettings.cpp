#include "Core/RuntimePCH.h"

#include "Core/Config.h"
#include "Core/EngineServices.h"
#include "Core/EngineSettings.h"
#include "Core/Logging/Log.h"
#include "Core/String/StringFormat.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "EngineSettings";

	EngineSettings& EngineSettings::Get()
	{
		return EngineServices::GetService<EngineSettings>("EngineSettings");
	}

	bool EngineSettings::Load(const String& sFileName, String& outErrorText)
	{
		outErrorText = nullptr;
		Config& config = Config::Get();

		if (!config.IsFileLoaded(sFileName))
		{
			outErrorText = "The configuration file '" + sFileName + "' was not loaded.";
			LOG_ERROR(kLogTag, "{}", outErrorText.GetData());
			return false;
		}

		ArrayList<String> missingKeys;

		auto requireString = [&](const char* pKey, String& outValue)
		{
			if (!config.Has(sFileName, pKey))
			{
				missingKeys.Add(pKey);
				return;
			}
			outValue = config.GetString(sFileName, pKey);
			if (outValue.IsEmpty())
			{
				missingKeys.Add(pKey);
			}
		};

		auto requireUInt32 = [&](const char* pKey, uint32& outValue)
		{
			if (!config.Has(sFileName, pKey))
			{
				missingKeys.Add(pKey);
				return;
			}
			outValue = config.GetUInt32(sFileName, pKey);
		};

		auto requireFloat = [&](const char* pKey, float& outValue)
		{
			if (!config.Has(sFileName, pKey))
			{
				missingKeys.Add(pKey);
				return;
			}
			outValue = config.GetFloat(sFileName, pKey);
		};

		auto requireBool = [&](const char* pKey, bool& outValue)
		{
			if (!config.Has(sFileName, pKey))
			{
				missingKeys.Add(pKey);
				return;
			}
			outValue = config.GetBool(sFileName, pKey);
		};

		// -------- window --------
		requireString("window.title", Window.sTitle);
		requireString("window.classNameSuffix", Window.sClassNameSuffix);
		requireUInt32("window.width", Window.uWidth);
		requireUInt32("window.height", Window.uHeight);

		// -------- graphics --------
		requireString("graphics.backend", Graphics.sBackend);
		requireString("graphics.engineName", Graphics.sEngineName);
		requireUInt32("graphics.bindlessCapacities[0]", Graphics.uBindlessCapacitySmall);
		requireUInt32("graphics.bindlessCapacities[1]", Graphics.uBindlessCapacityMedium);
		requireUInt32("graphics.bindlessCapacities[2]", Graphics.uBindlessCapacityLarge);
		requireUInt32("graphics.bindlessTextureCapacity", Graphics.uBindlessCapacityOverride);
		requireUInt32("graphics.framesInFlight", Graphics.uFramesInFlight);
		requireBool("graphics.enableValidation", Graphics.bEnableValidation);

		// -------- physics --------
		requireFloat("physics.gravity[0]", Physics.fGravityX);
		requireFloat("physics.gravity[1]", Physics.fGravityY);
		requireFloat("physics.gravity[2]", Physics.fGravityZ);
		requireFloat("physics.fixedStepSeconds", Physics.fFixedStepSeconds);
		requireUInt32("physics.solverIterationCount", Physics.uSolverIterationCount);
		requireUInt32("physics.maxSubstepsPerFrame", Physics.uMaxSubstepsPerFrame);
		requireFloat("physics.maximumStepSeconds", Physics.fMaximumStepSeconds);
		requireFloat("physics.minimumMass", Physics.fMinimumMass);
		requireFloat("physics.defaultFriction", Physics.fDefaultFriction);
		requireFloat("physics.defaultRestitution", Physics.fDefaultRestitution);
		requireFloat("physics.sleepDelaySeconds", Physics.fSleepDelaySeconds);
		requireFloat("physics.sleepSpeedThreshold", Physics.fSleepSpeedThreshold);
		requireFloat("physics.sleepAngularSpeedThreshold", Physics.fSleepAngularSpeedThreshold);
		requireFloat("physics.bounceSpeedThreshold", Physics.fBounceSpeedThreshold);
		requireFloat("physics.groundedNormalThreshold", Physics.fGroundedNormalThreshold);
		requireFloat("physics.wakeSpeedThreshold", Physics.fWakeSpeedThreshold);
		requireFloat("physics.minimumDirectionLength", Physics.fMinimumDirectionLength);
		requireFloat("physics.minimumTangentialSpeed", Physics.fMinimumTangentialSpeed);
		requireBool("physics.autoSimulation", Physics.bAutoSimulation);
		requireFloat("physics.defaultMass", Physics.fDefaultMass);
		requireBool("physics.defaultUseGravity", Physics.bDefaultUseGravity);
		requireFloat("physics.defaultGravityScale", Physics.fDefaultGravityScale);
		requireFloat("physics.defaultLinearDrag", Physics.fDefaultLinearDrag);
		requireFloat("physics.defaultAngularDrag", Physics.fDefaultAngularDrag);
		requireBool("physics.defaultFreezeRotation", Physics.bDefaultFreezeRotation);
		requireBool("physics.defaultKinematic", Physics.bDefaultKinematic);
		requireString("physics.collider.defaultShape", Physics.sColliderDefaultShape);
		requireString("physics.collider.defaultShape", Physics.sColliderDefaultShape);
		requireString("physics.collider.defaultShape", Physics.sColliderDefaultShape);
		requireFloat("physics.collider.defaultHalfExtents[0]", Physics.fColliderHalfExtentX);
		requireFloat("physics.collider.defaultHalfExtents[1]", Physics.fColliderHalfExtentY);
		requireFloat("physics.collider.defaultHalfExtents[2]", Physics.fColliderHalfExtentZ);
		requireFloat("physics.collider.defaultSphereRadius", Physics.fColliderSphereRadius);
		requireFloat("physics.collider.defaultFriction", Physics.fColliderFriction);
		requireFloat("physics.collider.defaultRestitution", Physics.fColliderRestitution);

		// -------- camera --------
		requireFloat("camera.fieldOfViewDegrees", Camera.fFieldOfViewDegrees);
		requireFloat("camera.orthographicSize", Camera.fOrthographicSize);
		requireFloat("camera.nearClipPlane", Camera.fNearClipPlane);
		requireFloat("camera.farClipPlane", Camera.fFarClipPlane);
		requireFloat("camera.focalLengthMillimetres", Camera.fFocalLengthMillimetres);
		requireFloat("camera.sensorWidthMillimetres", Camera.fSensorWidthMillimetres);
		requireFloat("camera.sensorHeightMillimetres", Camera.fSensorHeightMillimetres);
		requireFloat("camera.aperture", Camera.fAperture);
		requireFloat("camera.focusDistance", Camera.fFocusDistance);
		requireFloat("camera.minimumFieldOfViewDegrees", Camera.fMinimumFieldOfViewDegrees);
		requireFloat("camera.minimumClipPlaneDistance", Camera.fMinimumClipPlaneDistance);

		// -------- time --------
		requireFloat("time.maximumDeltaSeconds", Time.fMaximumDeltaSeconds);
		requireFloat("time.frameRateSmoothingWeight", Time.fFrameRateSmoothingWeight);

		// -------- jobs --------
		requireUInt32("jobs.workerCount", Jobs.uWorkerCount);

		// -------- logging --------
		requireBool("logging.enableFile", Logging.bEnableFile);
		requireBool("logging.enableConsole", Logging.bEnableConsole);
		requireBool("logging.enableDebug", Logging.bEnableDebug);
		requireString("logging.fileExtension", Logging.sFileExtension);
		requireString("logging.crashFileSuffix", Logging.sCrashFileSuffix);
		requireString("logging.timeStampFormat", Logging.sTimeStampFormat);

		// -------- scripting (the script backend's section) --------
		requireString("scripting.hostDirectoryName", ScriptBackend.sHostDirectoryName);
		requireString("scripting.netHostLibraryFileName", ScriptBackend.sNetHostLibraryFileName);
		requireString("scripting.bootstrapTypeName", ScriptBackend.sBootstrapTypeName);
		requireString("scripting.bootstrapMethodName", ScriptBackend.sBootstrapMethodName);
		requireUInt32("scripting.bridgeFunctionCount", ScriptBackend.uBridgeFunctionCount);
		requireUInt32("scripting.bridgeProtocolVersion", ScriptBackend.uBridgeProtocolVersion);

		// -------- render --------
		requireFloat("render.clearColor[0]", Render.fClearColorR);
		requireFloat("render.clearColor[1]", Render.fClearColorG);
		requireFloat("render.clearColor[2]", Render.fClearColorB);
		requireFloat("render.clearColor[3]", Render.fClearColorA);
		requireFloat("render.shadowDistance", Render.fShadowDistance);

		// -------- automation --------
		requireUInt32("automation.keyCursorMilliseconds", Automation.uKeyCursorMilliseconds);
		requireUInt32("automation.mouseCursorMilliseconds", Automation.uMouseCursorMilliseconds);
		requireUInt32("automation.resizeCursorMilliseconds", Automation.uResizeCursorMilliseconds);
		requireUInt32("automation.keyCursorGapMilliseconds", Automation.uKeyCursorGapMilliseconds);
		requireUInt32("automation.mouseCursorGapMilliseconds", Automation.uMouseCursorGapMilliseconds);
		requireUInt32("automation.resizeCursorGapMilliseconds", Automation.uResizeCursorGapMilliseconds);

		if (!missingKeys.IsEmpty())
		{
			String sMissingList;
			for (size_t nIndex = 0; nIndex < missingKeys.GetSize(); ++nIndex)
			{
				if (!sMissingList.IsEmpty())
				{
					sMissingList.Append(", ");
				}
				sMissingList.Append(missingKeys[nIndex]);
			}
			outErrorText = VspFormat::Format(
				"The configuration '{}' is missing {} required key(s): {}.",
				sFileName.GetData(), static_cast<uint32>(missingKeys.GetSize()), sMissingList.GetData());
			LOG_ERROR(kLogTag, "{}", outErrorText.GetData());
			return false;
		}

		m_bIsLoaded = true;
		LOG_INFO(kLogTag, "Engine settings loaded from '{}'.", sFileName.GetData());
		return true;
	}
}
