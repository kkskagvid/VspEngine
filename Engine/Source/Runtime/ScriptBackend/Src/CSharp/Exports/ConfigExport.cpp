#include "Core/RuntimePCH.h"

#include <cstring>

#include "Core/Config.h"
#include "Core/PlatformMisc.h"
#include "ScriptBackend/InteropExport.h"

namespace
{
	// Managed requests its defaults by document name. Keep the values in memory
	// so the existing imports work without staging configuration files.
	void AddColor(Vsp::YamlValue& group, const char* key, double r, double g, double b, double a)
	{
		auto& color = group.AddMember(key);
		for (double component : { r, g, b, a })
			color.AddElement().SetNumber(component);
	}

	bool LoadManagedDefaults(const Vsp::String& name)
	{
		Vsp::YamlValue root;
		if (name.Equals("engine.yaml"))
		{
			auto& render = root.AddMember("render");
			AddColor(render, "clearColor", 0.06, 0.06, 0.1, 1);
			render.AddMember("shadowDistance").SetNumber(0);
			root.AddMember("scripting").AddMember("exceptionPolicy").SetString("log");
		}
		else if (name.Equals("render.managed.yaml"))
		{
			auto& rendering = root.AddMember("rendering");
			AddColor(rendering, "defaultClearColor", 0, 0, 0, 1);
			auto& builtinPipeline = root.AddMember("builtinPipeline");
			builtinPipeline.AddMember("sceneShader").SetString("SceneView");
			builtinPipeline.AddMember("forwardLightMode").SetString("Forward");
			builtinPipeline.AddMember("unlitLightMode").SetString("Unlit");
			AddColor(builtinPipeline, "defaultMeshColor", 0.72, 0.74, 0.78, 1);
			auto& skybox = root.AddMember("skybox");
			skybox.AddMember("shader").SetString("Skybox");
			skybox.AddMember("sunAngularSizeDegrees").SetNumber(3.5);
			skybox.AddMember("sunIntensity").SetNumber(1);
			skybox.AddMember("zenithFalloff").SetNumber(0.65);
			skybox.AddMember("groundFalloff").SetNumber(0.5);
			skybox.AddMember("sunGlowFalloff").SetNumber(32);
			auto& postProcess = root.AddMember("postProcess");
			postProcess.AddMember("shader").SetString("PostProcess");
			postProcess.AddMember("prefilterPass").SetString("BloomPrefilter");
			postProcess.AddMember("blurPass").SetString("BloomBlur");
			postProcess.AddMember("compositePass").SetString("BloomComposite");
			postProcess.AddMember("defaultThreshold").SetNumber(0.85);
			postProcess.AddMember("defaultKnee").SetNumber(0.4);
			postProcess.AddMember("defaultIntensity").SetNumber(1);
			postProcess.AddMember("defaultDownsampleFactor").SetNumber(2);
			AddColor(postProcess, "clearColor", 0, 0, 0, 1);
			auto& shadows = root.AddMember("shadows");
			shadows.AddMember("shader").SetString("ShadowMap");
			shadows.AddMember("lightMode").SetString("ShadowCaster");
			shadows.AddMember("defaultResolution").SetNumber(1024);
			AddColor(shadows, "clearColor", 1, 1, 1, 1);
			AddColor(shadows, "backBufferClearColor", 0, 0, 0, 1);
		}
		else if (name.Equals("ui.yaml"))
		{
			auto& theme = root.AddMember("theme");
			AddColor(theme, "canvasColor", 0.05, 0.06, 0.08, 0);
			AddColor(theme, "panelColor", 0.11, 0.12, 0.15, 0.92);
			AddColor(theme, "surfaceColor", 0.16, 0.17, 0.21, 1);
			AddColor(theme, "surfaceHoverColor", 0.21, 0.23, 0.28, 1);
			AddColor(theme, "surfacePressedColor", 0.1, 0.11, 0.14, 1);
			AddColor(theme, "surfaceDisabledColor", 0.13, 0.13, 0.15, 1);
			AddColor(theme, "accentColor", 0.26, 0.56, 0.98, 1);
			AddColor(theme, "accentMutedColor", 0.26, 0.56, 0.98, 0.45);
			AddColor(theme, "borderColor", 1, 1, 1, 0.1);
			AddColor(theme, "dividerColor", 1, 1, 1, 0.06);
			AddColor(theme, "textColor", 0.92, 0.94, 0.97, 1);
			AddColor(theme, "textMutedColor", 0.62, 0.66, 0.72, 1);
			AddColor(theme, "textOnAccentColor", 1, 1, 1, 1);
			AddColor(theme, "textDisabledColor", 0.45, 0.47, 0.52, 1);
			theme.AddMember("controlHeight").SetNumber(34);
			theme.AddMember("controlPaddingX").SetNumber(14);
			theme.AddMember("controlPaddingY").SetNumber(8);
			theme.AddMember("spacing").SetNumber(8);
			theme.AddMember("panelPadding").SetNumber(14);
			theme.AddMember("lineThickness").SetNumber(1);
			theme.AddMember("clickDragThreshold").SetNumber(6);
			auto& text = root.AddMember("text");
			text.AddMember("canvasDefaultPixelSize").SetNumber(18);
			text.AddMember("fallbackPixelSize").SetNumber(16);
			text.AddMember("ellipsis").SetString("...");
			auto& widgets = root.AddMember("widgets");
			AddColor(widgets, "defaultTextColor", 1, 1, 1, 1);
			AddColor(widgets, "defaultImageColor", 1, 1, 1, 1);
			AddColor(widgets, "defaultImageBorderColor", 0, 0, 0, 0);
			widgets.AddMember("panelTitleHeight").SetNumber(22);
			widgets.AddMember("scrollbarThumbFraction").SetNumber(0.25);
			widgets.AddMember("menuMinimumWidth").SetNumber(60);
			widgets.AddMember("numericFieldDecimals").SetNumber(3);
			widgets.AddMember("colorPickerCheckerSteps").SetNumber(8);
			widgets.AddMember("colorPickerHueSteps").SetNumber(24);
			auto& renderer = root.AddMember("renderer");
			renderer.AddMember("shaderName").SetString("UiQuad");
			renderer.AddMember("maxQuadCount").SetNumber(4096);
			auto& layout = root.AddMember("layout");
			layout.AddMember("fileExtension").SetString(".yaml");
		}
		else if (name.Equals("profiler.yaml"))
		{
			auto& panel = root.AddMember("panel");
			panel.AddMember("title").SetString("Profiler");
			panel.AddMember("width").SetNumber(260);
			panel.AddMember("height").SetNumber(120);
			auto& metrics = root.AddMember("metrics");
			metrics.AddMember("rowHeight").SetNumber(15);
			metrics.AddMember("rowInset").SetNumber(8);
			metrics.AddMember("smoothingFactor").SetNumber(0.1);
			metrics.AddMember("budgetMilliseconds").SetNumber(16.6667);
			metrics.AddMember("barHeight").SetNumber(4);
			metrics.AddMember("resetButtonWidth").SetNumber(60);
			metrics.AddMember("resetButtonHeight").SetNumber(16);
			metrics.AddMember("resetButtonBottomInset").SetNumber(20);
			metrics.AddMember("barRowGap").SetNumber(2);
			auto& labels = root.AddMember("labels");
			labels.AddMember("frame").SetString("Frame");
			labels.AddMember("peak").SetString("Peak");
			labels.AddMember("fps").SetString("FPS");
			labels.AddMember("frames").SetString("Frames");
			labels.AddMember("fixedStep").SetString("Fixed step");
			labels.AddMember("reset").SetString("Reset");
			labels.AddMember("placeholder").SetString("--");
			labels.AddMember("fixedStepOff").SetString("off");
			labels.AddMember("millisecondsSuffix").SetString(" ms");
		}
		else
		{
			return false;
		}
		Vsp::Config::Get().SetDocument(name, root);
		return true;
	}

	int32 CopyConfigString(const Vsp::String& sValue, char* pOutUtf8, int32 nCapacity)
	{
		if (pOutUtf8 == nullptr || nCapacity <= 0)
		{
			return -1;
		}
		const int32 nByteCount = static_cast<int32>(sValue.GetByteLength());
		const int32 nCopyCount = (nByteCount < (nCapacity - 1)) ? nByteCount : (nCapacity - 1);
		std::memcpy(pOutUtf8, sValue.GetData(), static_cast<size_t>(nCopyCount));
		pOutUtf8[nCopyCount] = '\0';
		return nCopyCount;
	}
}

CSHARP_EXPORT int32 VspConfig_GetString(const char* pFileName, const char* pKey, char* pOutUtf8, int32 nCapacity)
{
	if (pFileName == nullptr || pKey == nullptr)
	{
		return -1;
	}
	Vsp::Config& config = Vsp::Config::Get();
	if (!config.Has(pFileName, pKey))
	{
		return -1;
	}
	return CopyConfigString(config.GetString(pFileName, pKey), pOutUtf8, nCapacity);
}

CSHARP_EXPORT float VspConfig_GetFloat(const char* pFileName, const char* pKey)
{
	return (pFileName != nullptr && pKey != nullptr) ? Vsp::Config::Get().GetFloat(pFileName, pKey) : 0.0f;
}

CSHARP_EXPORT int32 VspConfig_GetInt(const char* pFileName, const char* pKey)
{
	return (pFileName != nullptr && pKey != nullptr) ? Vsp::Config::Get().GetInt(pFileName, pKey) : 0;
}

CSHARP_EXPORT int32 VspConfig_GetBool(const char* pFileName, const char* pKey)
{
	return (pFileName != nullptr && pKey != nullptr && Vsp::Config::Get().GetBool(pFileName, pKey)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspConfig_Has(const char* pFileName, const char* pKey)
{
	return (pFileName != nullptr && pKey != nullptr && Vsp::Config::Get().Has(pFileName, pKey)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspConfig_GetDirectory(char* pOutUtf8, int32 nCapacity)
{
	return CopyConfigString(Vsp::Config::Get().GetDirectory(), pOutUtf8, nCapacity);
}

// Loads a configuration file on demand (a managed module that owns its own
// document, e.g. ui.yaml). Returns 1 on success; the reason is logged by Core.
CSHARP_EXPORT int32 VspConfig_LoadFile(const char* pFileName)
{
	if (pFileName == nullptr)
	{
		return 0;
	}

	auto& config = Vsp::Config::Get();
	const Vsp::String name(pFileName);
	if (config.IsFileLoaded(name)) return 1;
	if (name.Equals("engine.yaml") || !Vsp::PlatformMisc::DoesFileExist(config.GetDirectory() + "/" + name))
	{
		if (LoadManagedDefaults(name)) return 1;
	}

	Vsp::String sErrorText;
	return config.LoadFile(name, sErrorText) ? 1 : 0;
}
