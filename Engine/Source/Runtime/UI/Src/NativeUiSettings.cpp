#include "Core/RuntimePCH.h"

#include "Core/Config.h"
#include "Core/Logging/Log.h"
#include "UI/NativeUiSettings.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "NativeUiSettings";
	static constexpr const char* k_pConfigFileName = "ui-native.yaml";

	namespace
	{
		// Reads the whole document into the typed view. One function so the key set
		// is visible in one place and a new metric is one line, not a new reader.
		void ReadSettings(NativeUiSettings& settings)
		{
			Config& config = Config::Get();

			if (!config.IsFileLoaded(k_pConfigFileName))
			{
				VspString sConfigError;
				if (!config.LoadFile(k_pConfigFileName, sConfigError))
				{
					LOG_ERROR(kLogTag, "The native UI configuration '{}' could not be loaded: {}.",
						k_pConfigFileName, sConfigError.GetData());
					return;
				}
			}

			settings.fDefaultPaddingLeft = config.GetFloat(k_pConfigFileName, "layout.defaultPaddingLeft");
			settings.fDefaultPaddingTop = config.GetFloat(k_pConfigFileName, "layout.defaultPaddingTop");
			settings.fDefaultPaddingRight = config.GetFloat(k_pConfigFileName, "layout.defaultPaddingRight");
			settings.fDefaultPaddingBottom = config.GetFloat(k_pConfigFileName, "layout.defaultPaddingBottom");
			settings.fDefaultSpacing = config.GetFloat(k_pConfigFileName, "layout.defaultSpacing");
			settings.uDefaultWidthMode = config.GetUInt32(k_pConfigFileName, "layout.defaultWidthMode");
			settings.fDefaultWidthValue = config.GetFloat(k_pConfigFileName, "layout.defaultWidthValue");
			settings.uDefaultHeightMode = config.GetUInt32(k_pConfigFileName, "layout.defaultHeightMode");
			settings.fDefaultHeightValue = config.GetFloat(k_pConfigFileName, "layout.defaultHeightValue");
			settings.uMaxWidgetCount = config.GetUInt32(k_pConfigFileName, "layout.maxWidgetCount");
			settings.uLayoutTextPoolByteCount = config.GetUInt32(k_pConfigFileName, "layout.textPoolBytes");

			settings.uDrawListMaxCommandCount = config.GetUInt32(k_pConfigFileName, "drawList.maxCommands");
			settings.uDrawListTextPoolByteCount = config.GetUInt32(k_pConfigFileName, "drawList.textPoolBytes");

			settings.uWidgetCommandMaxCommandCount = config.GetUInt32(k_pConfigFileName, "widgetCommand.maxCommands");
			settings.uWidgetCommandTextPoolByteCount = config.GetUInt32(k_pConfigFileName, "widgetCommand.textPoolBytes");

			settings.uMaxQueuedPointerEventCount = config.GetUInt32(k_pConfigFileName, "frame.maxQueuedPointerEvents");
			settings.uMaxQueuedEventCount = config.GetUInt32(k_pConfigFileName, "frame.maxQueuedEvents");

			settings.uFontAtlasSize = config.GetUInt32(k_pConfigFileName, "font.atlasSize");
			settings.fFontMinimumPixelSize = config.GetFloat(k_pConfigFileName, "font.minimumPixelSize");
			settings.fFontMaximumPixelSize = config.GetFloat(k_pConfigFileName, "font.maximumPixelSize");

			settings.bIsLoaded = true;

			// The values the UI cannot run without are checked here, once, so the
			// failure is one clear line rather than a frame of silently empty
			// output.
			if (settings.uMaxWidgetCount == 0 || settings.uLayoutTextPoolByteCount == 0 ||
				settings.uDrawListMaxCommandCount == 0 || settings.uDrawListTextPoolByteCount == 0 ||
				settings.uWidgetCommandMaxCommandCount == 0 || settings.uWidgetCommandTextPoolByteCount == 0 ||
				settings.uMaxQueuedPointerEventCount == 0 || settings.uMaxQueuedEventCount == 0 ||
				settings.uFontAtlasSize == 0 || settings.fFontMinimumPixelSize <= 0.0f ||
				settings.fFontMaximumPixelSize <= settings.fFontMinimumPixelSize)
			{
				LOG_ERROR(kLogTag,
					"The native UI configuration '{}' leaves a required limit at zero; the UI cannot run with it.",
					k_pConfigFileName);
			}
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
