#include "Core/RuntimePCH.h"

#include "Core/Config.h"
#include "Core/EngineSettings.h"
#include "Core/String/String.h"
#include "Core/VspPathBuilder.h"
#include "Resource/SubsystemConfig.h"
#include "Resource/VspPaths.h"

namespace Vsp
{
	// The documents this module is the ONE reader of. The names are also the keys
	// Core/Config stores them under, so every later reader (managed ui.yaml
	// access included) sees the same parsed copy.
	static constexpr const char* k_pRenderConfigFileName = "render.yaml";
	static constexpr const char* k_pUiConfigFileName = "ui.yaml";
	static constexpr const char* k_pUiNativeConfigFileName = "ui-native.yaml";

	namespace
	{
		// ---------------------------------------------------------------------
		// The failure report
		// ---------------------------------------------------------------------
		// One entry per missing required key, formatted "<file>:<dotted.key>".
		// A document that could not be read at all is one entry too, so the host
		// prints ONE message that names everything wrong with the deployment
		// instead of one line per subsystem.
		// ---------------------------------------------------------------------
		class FailureReport
		{
		public:
			void AddKey(const char* pFileName, const char* pKey)
			{
				String entry(pFileName);
				entry.Append(":");
				entry.Append(pKey);
				m_Entries.Add(entry);
			}

			void AddUnreadableDocument(const char* pFileName, const String& sReason)
			{
				String entry(pFileName);
				entry.Append(":<could not be loaded");
				if (!sReason.IsEmpty())
				{
					entry.Append(": ");
					entry.Append(sReason);
				}
				entry.Append(">");
				m_Entries.Add(entry);
			}

			bool IsEmpty() const { return m_Entries.IsEmpty(); }

			String ToString() const
			{
				String text;
				for (size_t nIndex = 0; nIndex < m_Entries.GetSize(); ++nIndex)
				{
					if (!text.IsEmpty())
					{
						text.Append(", ");
					}
					text.Append(m_Entries[nIndex]);
				}
				return text;
			}

		private:
			ArrayList<String> m_Entries;
		};

		// Loads one subsystem document from the run's Resource directory into the
		// Core/Config cache. A document some other reader already loaded is the
		// SAME parsed copy - this is what keeps the file read once per process.
		bool LoadDocument(const char* pFileName, const String& sResourceDirectory, FailureReport& report)
		{
			Config& config = Config::Get();
			if (config.IsFileLoaded(pFileName))
			{
				return true;
			}

			const String sFilePath = VspPathBuilder(sResourceDirectory).ToPathWith(pFileName);
			String sErrorText;
			if (!config.LoadFileAtPath(pFileName, sFilePath, sErrorText))
			{
				report.AddUnreadableDocument(pFileName, sErrorText);
				return false;
			}
			return true;
		}

		// ---------------------------------------------------------------------
		// The required-key reader
		// ---------------------------------------------------------------------
		// Every helper records the dotted key when it is absent (or empty where an
		// empty value cannot work) and otherwise writes the parsed value. Nothing
		// here invents a default: the parsed struct is only published when the
		// report stayed empty, so the constructors that consume it can never see a
		// silently zeroed limit that came from a forgotten key.
		// ---------------------------------------------------------------------
		class DocumentValidator
		{
		public:
			DocumentValidator(Config& config, const char* pFileName, FailureReport& report)
				: m_Config(config)
				, m_pFileName(pFileName)
				, m_Report(report)
			{
			}

			void RequirePresence(const char* pKey)
			{
				if (!m_Config.Has(m_pFileName, pKey))
				{
					m_Report.AddKey(m_pFileName, pKey);
				}
			}

			void RequireUInt(const char* pKey, uint32& outValue)
			{
				if (!m_Config.Has(m_pFileName, pKey))
				{
					m_Report.AddKey(m_pFileName, pKey);
					return;
				}
				outValue = m_Config.GetUInt32(m_pFileName, pKey);
			}

			// A LIMIT of zero is a subsystem that does nothing (a frame that records
			// no command, a buffer with no capacity): it is refused at startup, which
			// is the whole point of validating before construction.
			void RequirePositiveUInt(const char* pKey, uint32& outValue)
			{
				RequireUInt(pKey, outValue);
				if (m_Config.Has(m_pFileName, pKey) && outValue == 0)
				{
					m_Report.AddKey(m_pFileName, pKey);
				}
			}

			void RequireFloat(const char* pKey, float& outValue)
			{
				if (!m_Config.Has(m_pFileName, pKey))
				{
					m_Report.AddKey(m_pFileName, pKey);
					return;
				}
				outValue = m_Config.GetFloat(m_pFileName, pKey);
			}

			void RequirePositiveFloat(const char* pKey, float& outValue)
			{
				RequireFloat(pKey, outValue);
				if (m_Config.Has(m_pFileName, pKey) && !(outValue > 0.0f))
				{
					m_Report.AddKey(m_pFileName, pKey);
				}
			}

			void RequireBool(const char* pKey, bool& outValue)
			{
				if (!m_Config.Has(m_pFileName, pKey))
				{
					m_Report.AddKey(m_pFileName, pKey);
					return;
				}
				outValue = m_Config.GetBool(m_pFileName, pKey);
			}

			// An empty string is a legitimate value for some keys (a device-name
			// preference of "" means "no name preference"), so emptiness is a
			// separate decision from presence.
			void RequireString(const char* pKey, String& outValue, bool bAllowEmpty)
			{
				if (!m_Config.Has(m_pFileName, pKey))
				{
					m_Report.AddKey(m_pFileName, pKey);
					return;
				}
				outValue = m_Config.GetString(m_pFileName, pKey);
				if (!bAllowEmpty && outValue.IsEmpty())
				{
					m_Report.AddKey(m_pFileName, pKey);
				}
			}

			// The no-value forms: a key that must be present and carry a usable
			// value, where the validator has nothing to store in the typed struct
			// (ui.yaml's values belong to managed code).
			void RequireNonEmptyString(const char* pKey)
			{
				if (!m_Config.Has(m_pFileName, pKey))
				{
					m_Report.AddKey(m_pFileName, pKey);
					return;
				}
				if (m_Config.GetString(m_pFileName, pKey).IsEmpty())
				{
					m_Report.AddKey(m_pFileName, pKey);
				}
			}

			void RequireNonZeroUInt(const char* pKey)
			{
				if (!m_Config.Has(m_pFileName, pKey))
				{
					m_Report.AddKey(m_pFileName, pKey);
					return;
				}
				if (m_Config.GetUInt32(m_pFileName, pKey) == 0)
				{
					m_Report.AddKey(m_pFileName, pKey);
				}
			}

			// A colour is a four-element array read component by component
			// ("key[0]".."key[3]") by the managed side; a three-element colour
			// would paint with a zero alpha and never be reported, so the whole
			// array is one required key.
			void RequireColor(const char* pKey)
			{
				if (!m_Config.Has(m_pFileName, pKey))
				{
					m_Report.AddKey(m_pFileName, pKey);
					return;
				}
				if (m_Config.GetFloatArray(m_pFileName, pKey).GetSize() < 4)
				{
					m_Report.AddKey(m_pFileName, pKey);
				}
			}

		private:
			Config& m_Config;
			const char* m_pFileName;
			FailureReport& m_Report;
		};

		// ---------------------------------------------------------------------
		// render.yaml
		// ---------------------------------------------------------------------
		void ValidateRenderDocument(Config& config, FailureReport& report, RenderLimits& outLimits)
		{
			DocumentValidator validator(config, k_pRenderConfigFileName, report);

			// The RHI's frame limits.
			validator.RequirePositiveUInt("rhi.maxRecordedCommands", outLimits.uMaxRecordedCommands);
			validator.RequirePositiveUInt("rhi.maxDrawConstantBufferCount", outLimits.uMaxDrawConstantBufferCount);
			validator.RequirePositiveUInt("rhi.maxPipelineBuilderCount", outLimits.uMaxPipelineBuilderCount);

			// The GPU allocator's block policy.
			validator.RequirePositiveUInt("rhi.gpuAllocator.defaultBlockBytes", outLimits.uGpuAllocatorDefaultBlockBytes);
			validator.RequirePositiveUInt("rhi.gpuAllocator.minimumBlockBytes", outLimits.uGpuAllocatorMinimumBlockBytes);
			validator.RequirePositiveUInt("rhi.gpuAllocator.maximumAutoBlockBytes", outLimits.uGpuAllocatorMaximumAutoBlockBytes);

			// Swapchain buffering.
			validator.RequirePositiveUInt("rhi.swapChain.preferredImageCount", outLimits.uPreferredSwapChainImageCount);

			// Physical-device ranking. The preferred name may be empty; the key is
			// still part of the document's contract.
			validator.RequireBool("rhi.deviceSelection.preferDiscreteGpu", outLimits.bPreferDiscreteGpu);
			validator.RequireString("rhi.deviceSelection.preferredDeviceName", outLimits.sPreferredDeviceName, true);

			// The UI renderer's image ceilings.
			validator.RequirePositiveUInt("uiRenderer.maxVertexCount", outLimits.uUiMaxVertexCount);
			validator.RequirePositiveUInt("uiRenderer.maxIndexCount", outLimits.uUiMaxIndexCount);

			// The shadow distance used when a frame's camera gives none.
			validator.RequirePositiveFloat("shadows.fallbackRadius", outLimits.fShadowFallbackRadius);

			// The block range is one policy, not three independent numbers: a default
			// outside [minimum, maximum] is clamped with an error at first use, so it
			// is refused here instead. Only checked when all three parsed (> 0), so a
			// missing key is not reported twice.
			const bool bHasAllocatorRange = outLimits.uGpuAllocatorMinimumBlockBytes > 0 &&
				outLimits.uGpuAllocatorMaximumAutoBlockBytes > 0 &&
				outLimits.uGpuAllocatorDefaultBlockBytes > 0;
			if (bHasAllocatorRange)
			{
				if (outLimits.uGpuAllocatorMaximumAutoBlockBytes < outLimits.uGpuAllocatorMinimumBlockBytes)
				{
					report.AddKey(k_pRenderConfigFileName, "rhi.gpuAllocator.maximumAutoBlockBytes");
				}
				if (outLimits.uGpuAllocatorDefaultBlockBytes < outLimits.uGpuAllocatorMinimumBlockBytes ||
					outLimits.uGpuAllocatorDefaultBlockBytes > outLimits.uGpuAllocatorMaximumAutoBlockBytes)
				{
					report.AddKey(k_pRenderConfigFileName, "rhi.gpuAllocator.defaultBlockBytes");
				}
			}
		}

		// ---------------------------------------------------------------------
		// ui-native.yaml
		// ---------------------------------------------------------------------
		// The native UI's metrics may legitimately be zero (a padding, a spacing,
		// the Auto size mode's 0), so those are presence-checked; every CAPACITY is
		// a limit and must be greater than zero.
		void ValidateUiNativeDocument(Config& config, FailureReport& report, UiLimits& outLimits)
		{
			DocumentValidator validator(config, k_pUiNativeConfigFileName, report);

			// -------- layout --------
			validator.RequireFloat("layout.defaultPaddingLeft", outLimits.fDefaultPaddingLeft);
			validator.RequireFloat("layout.defaultPaddingTop", outLimits.fDefaultPaddingTop);
			validator.RequireFloat("layout.defaultPaddingRight", outLimits.fDefaultPaddingRight);
			validator.RequireFloat("layout.defaultPaddingBottom", outLimits.fDefaultPaddingBottom);
			validator.RequireFloat("layout.defaultSpacing", outLimits.fDefaultSpacing);
			validator.RequireUInt("layout.defaultWidthMode", outLimits.uDefaultWidthMode);
			validator.RequireFloat("layout.defaultWidthValue", outLimits.fDefaultWidthValue);
			validator.RequireUInt("layout.defaultHeightMode", outLimits.uDefaultHeightMode);
			validator.RequireFloat("layout.defaultHeightValue", outLimits.fDefaultHeightValue);
			validator.RequirePositiveUInt("layout.maxWidgetCount", outLimits.uMaxWidgetCount);
			validator.RequirePositiveUInt("layout.textPoolBytes", outLimits.uLayoutTextPoolByteCount);

			// -------- draw list --------
			validator.RequirePositiveUInt("drawList.maxCommands", outLimits.uDrawListMaxCommandCount);
			validator.RequirePositiveUInt("drawList.textPoolBytes", outLimits.uDrawListTextPoolByteCount);

			// -------- immediate-mode command buffer --------
			validator.RequirePositiveUInt("widgetCommand.maxCommands", outLimits.uWidgetCommandMaxCommandCount);
			validator.RequirePositiveUInt("widgetCommand.textPoolBytes", outLimits.uWidgetCommandTextPoolByteCount);

			// -------- frame event queues --------
			validator.RequirePositiveUInt("frame.maxQueuedPointerEvents", outLimits.uMaxQueuedPointerEventCount);
			validator.RequirePositiveUInt("frame.maxQueuedEvents", outLimits.uMaxQueuedEventCount);

			// -------- font --------
			validator.RequirePositiveUInt("font.atlasSize", outLimits.uFontAtlasSize);
			validator.RequirePositiveFloat("font.minimumPixelSize", outLimits.fFontMinimumPixelSize);
			validator.RequirePositiveFloat("font.maximumPixelSize", outLimits.fFontMaximumPixelSize);

			// A font range with no room in it is not a range; the UI would refuse
			// every pixel size. Report the upper bound, the number that has to move.
			if (outLimits.fFontMinimumPixelSize > 0.0f &&
				outLimits.fFontMaximumPixelSize > 0.0f &&
				outLimits.fFontMaximumPixelSize <= outLimits.fFontMinimumPixelSize)
			{
				report.AddKey(k_pUiNativeConfigFileName, "font.maximumPixelSize");
			}
		}

		// ---------------------------------------------------------------------
		// ui.yaml
		// ---------------------------------------------------------------------
		// ui.yaml is the MANAGED UI wrapper's document (theme, text, widget
		// defaults, the UI shader's name and quad budget). Its values are read by
		// managed code through the configuration ABI, so there is no native typed
		// copy - but it is still validated here, once, so a deployment without a
		// theme is refused at startup instead of painting zeros on the first frame.
		void ValidateUiDocument(Config& config, FailureReport& report)
		{
			DocumentValidator validator(config, k_pUiConfigFileName, report);

			// -------- theme colours (four components each) --------
			validator.RequireColor("theme.canvasColor");
			validator.RequireColor("theme.panelColor");
			validator.RequireColor("theme.surfaceColor");
			validator.RequireColor("theme.surfaceHoverColor");
			validator.RequireColor("theme.surfacePressedColor");
			validator.RequireColor("theme.surfaceDisabledColor");
			validator.RequireColor("theme.accentColor");
			validator.RequireColor("theme.accentMutedColor");
			validator.RequireColor("theme.borderColor");
			validator.RequireColor("theme.dividerColor");
			validator.RequireColor("theme.textColor");
			validator.RequireColor("theme.textMutedColor");
			validator.RequireColor("theme.textOnAccentColor");
			validator.RequireColor("theme.textDisabledColor");

			// -------- theme measurements --------
			validator.RequirePresence("theme.controlHeight");
			validator.RequirePresence("theme.controlPaddingX");
			validator.RequirePresence("theme.controlPaddingY");
			validator.RequirePresence("theme.spacing");
			validator.RequirePresence("theme.panelPadding");
			validator.RequirePresence("theme.lineThickness");
			validator.RequirePresence("theme.clickDragThreshold");

			// -------- text --------
			validator.RequirePresence("text.canvasDefaultPixelSize");
			validator.RequirePresence("text.fallbackPixelSize");
			validator.RequirePresence("text.ellipsis");

			// -------- widget defaults --------
			validator.RequireColor("widgets.defaultTextColor");
			validator.RequireColor("widgets.defaultImageColor");
			validator.RequireColor("widgets.defaultImageBorderColor");
			validator.RequirePresence("widgets.panelTitleHeight");
			validator.RequirePresence("widgets.scrollbarThumbFraction");
			validator.RequirePresence("widgets.menuMinimumWidth");
			validator.RequirePresence("widgets.numericFieldDecimals");
			validator.RequirePresence("widgets.colorPickerCheckerSteps");
			validator.RequirePresence("widgets.colorPickerHueSteps");

			// -------- the managed UI renderer --------
			validator.RequireNonEmptyString("renderer.shaderName");
			validator.RequireNonZeroUInt("renderer.maxQuadCount");

			// -------- the layout loader --------
			validator.RequireNonEmptyString("layout.fileExtension");
		}
	}

	bool LoadAndValidateSubsystemConfigs(String& outMissingKeysReport)
	{
		outMissingKeysReport = String();

		// The documents are located through the PATH CONFIGURATION, not through
		// whatever Config directory the host happened to set: the validator must
		// not depend on the order the host does its own setup in.
		VspPaths& paths = VspPaths::Get();
		if (!paths.IsLoaded())
		{
			outMissingKeysReport =
				"VspPaths.yaml is not loaded; the subsystem documents (render.yaml, ui.yaml, ui-native.yaml) cannot be located.";
			return false;
		}

		FailureReport report;
		const String sResourceDirectory = paths.ResolveResourceDirectory();

		const bool bRenderLoaded = LoadDocument(k_pRenderConfigFileName, sResourceDirectory, report);
		const bool bUiLoaded = LoadDocument(k_pUiConfigFileName, sResourceDirectory, report);
		const bool bUiNativeLoaded = LoadDocument(k_pUiNativeConfigFileName, sResourceDirectory, report);

		Config& config = Config::Get();
		RenderLimits renderLimits;
		UiLimits uiLimits;

		if (bRenderLoaded)
		{
			ValidateRenderDocument(config, report, renderLimits);
		}
		if (bUiLoaded)
		{
			ValidateUiDocument(config, report);
		}
		if (bUiNativeLoaded)
		{
			ValidateUiNativeDocument(config, report, uiLimits);
		}

		if (!report.IsEmpty())
		{
			// NOT logged here: the host owns the one line it refuses to start with,
			// so the whole list appears exactly once.
			outMissingKeysReport = report.ToString();
			return false;
		}

		// Publish the typed object every constructor reads instead of opening
		// Config itself. Only complete documents reach this point, so no consumer
		// can observe a zero limit.
		EngineSettings& settings = EngineSettings::Get();
		settings.Subsystem.Render = renderLimits;
		settings.Subsystem.Ui = uiLimits;
		settings.Subsystem.bIsValidated = true;
		return true;
	}
}
