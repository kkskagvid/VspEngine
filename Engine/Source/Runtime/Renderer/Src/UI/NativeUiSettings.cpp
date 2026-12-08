#include "Core/RuntimePCH.h"

#include "Core/EngineSettings.h"
#include "Core/Logging/Log.h"
#include "Renderer/UI/NativeUiSettings.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "NativeUiSettings";

	namespace
	{
		// Copies the validated typed view into the UI's own structure. ui-native.yaml
		// was parsed and validated ONCE at startup by Resource/SubsystemConfig.cpp;
		// this singleton no longer opens the document, so the UI cannot read a
		// second, unvalidated copy of its own metrics.
		void ReadSettings(NativeUiSettings& settings)
		{
			const SubsystemConfig& subsystem = EngineSettings::Get().Subsystem;
			if (!subsystem.bIsValidated)
			{
				LOG_ERROR(kLogTag,
					"The validated subsystem documents are not loaded; the native UI has no metrics and cannot run.");
				return;
			}

			const UiLimits& limits = subsystem.Ui;
			settings.fDefaultPaddingLeft = limits.fDefaultPaddingLeft;
			settings.fDefaultPaddingTop = limits.fDefaultPaddingTop;
			settings.fDefaultPaddingRight = limits.fDefaultPaddingRight;
			settings.fDefaultPaddingBottom = limits.fDefaultPaddingBottom;
			settings.fDefaultSpacing = limits.fDefaultSpacing;
			settings.uDefaultWidthMode = limits.uDefaultWidthMode;
			settings.fDefaultWidthValue = limits.fDefaultWidthValue;
			settings.uDefaultHeightMode = limits.uDefaultHeightMode;
			settings.fDefaultHeightValue = limits.fDefaultHeightValue;
			settings.uMaxWidgetCount = limits.uMaxWidgetCount;
			settings.uLayoutTextPoolByteCount = limits.uLayoutTextPoolByteCount;

			settings.uDrawListMaxCommandCount = limits.uDrawListMaxCommandCount;
			settings.uDrawListTextPoolByteCount = limits.uDrawListTextPoolByteCount;

			settings.uWidgetCommandMaxCommandCount = limits.uWidgetCommandMaxCommandCount;
			settings.uWidgetCommandTextPoolByteCount = limits.uWidgetCommandTextPoolByteCount;

			settings.uMaxQueuedPointerEventCount = limits.uMaxQueuedPointerEventCount;
			settings.uMaxQueuedEventCount = limits.uMaxQueuedEventCount;

			settings.uFontAtlasSize = limits.uFontAtlasSize;
			settings.fFontMinimumPixelSize = limits.fFontMinimumPixelSize;
			settings.fFontMaximumPixelSize = limits.fFontMaximumPixelSize;

			settings.bIsLoaded = true;
		}
	}

	const NativeUiSettings& GetNativeUiSettings()
	{
		// Function-local static: the file is read once per process, on the frame
		// thread that first touches the UI (EngineServices already gives the UI
		// services one owner thread).
		static const NativeUiSettings s_Settings = []()
		{
			NativeUiSettings settings;
			ReadSettings(settings);
			return settings;
		}();
		return s_Settings;
	}
}
