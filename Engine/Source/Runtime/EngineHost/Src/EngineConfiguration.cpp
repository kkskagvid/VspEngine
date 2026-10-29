#include "Core/RuntimePCH.h"

#include "Core/PlatformMisc.h"
#include "EngineHost/EngineConfiguration.h"
#include "Core/Json/JsonReader.h"
#include "Core/Logging/Log.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "EngineConfiguration";

	// Reads one string member, but only when the member is present, is a string and
	// is not empty - which is how "not configured" is spelled without erasing a
	// default the engine already has.
	static void ApplyOptionalStringMember(const JsonValue& object, const char* pMemberName, VspString& outValue)
	{
		const JsonValue& value = object[pMemberName];
		if (!value.IsValid() || value.GetType() != JsonValue::Type::String)
		{
			return;
		}

		if (!value.GetString().IsEmpty())
		{
			outValue = value.GetString();
		}
	}

	void EngineConfiguration::ApplyDefaults()
	{
		m_uWindowWidth = k_nDefaultWindowWidth;
		m_uWindowHeight = k_nDefaultWindowHeight;
		m_sWindowTitle = k_pDefaultWindowTitle;
		m_sGraphicsBackend = k_pDefaultGraphicsBackend;
		m_uBindlessTextureCapacity = k_nDefaultBindlessTextureCapacity;
	}

	bool EngineConfiguration::Load(const VspString& sConfigurationFilePath)
	{
		ApplyDefaults();
		m_bIsLoaded = false;
		m_sConfigurationFilePath.Clear();

		if (sConfigurationFilePath.IsEmpty())
		{
			LOG_INFO(kLogTag, "No engine configuration is named; the built-in engine defaults are used.");
			return false;
		}

		// A file that is NOT THERE is an ordinary run of a project that ships no
		// engine.json, not a mistake - so it is reported at Info. A file that IS
		// there and cannot be read is a mistake, and says so as a Warning. Telling
		// the two apart is what keeps a missing optional file from reading like a
		// broken one.
		if (!PlatformMisc::DoesFileExist(sConfigurationFilePath))
		{
			LOG_INFO(kLogTag, "The engine configuration '{}' is not present; the built-in engine defaults are used.",
				sConfigurationFilePath.GetData());
			return false;
		}

		JsonValue configuration;
		VspString sErrorText;
		if (!JsonReader::ParseFile(sConfigurationFilePath, configuration, sErrorText))
		{
			LOG_WARNING(kLogTag, "The engine configuration '{}' could not be read: {}; the built-in engine defaults are used.",
				sConfigurationFilePath.GetData(), sErrorText.GetData());
			return false;
		}

		const JsonValue& window = configuration["window"];
		m_uWindowWidth = window.GetMemberUInt32("width", m_uWindowWidth);
		m_uWindowHeight = window.GetMemberUInt32("height", m_uWindowHeight);
		ApplyOptionalStringMember(window, "title", m_sWindowTitle);

		const JsonValue& graphics = configuration["graphics"];
		ApplyOptionalStringMember(graphics, "backend", m_sGraphicsBackend);

		// 0 means "ask the device", which is spelled by simply NOT naming a
		// capacity - a file that says 0 and a file that says nothing both leave the
		// engine to measure. A named value that is not a number keeps the default,
		// like every other member of this file.
		m_uBindlessTextureCapacity = graphics.GetMemberUInt32(
			"bindlessTextureCapacity", m_uBindlessTextureCapacity);

		m_sConfigurationFilePath = sConfigurationFilePath;
		m_bIsLoaded = true;

		LOG_INFO(kLogTag,
			"Engine configuration '{}' loaded (window {}x{} '{}', graphics backend '{}', "
			"bindless texture capacity {} - 0 is measured from the device).",
			m_sConfigurationFilePath.GetData(), m_uWindowWidth, m_uWindowHeight,
			m_sWindowTitle.GetData(), m_sGraphicsBackend.GetData(), m_uBindlessTextureCapacity);
		return true;
	}
}
