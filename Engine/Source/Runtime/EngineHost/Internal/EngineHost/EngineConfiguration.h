#pragma once

#include "Core/Core.h"
#include "Core/String/VspString.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// EngineConfiguration
	// -------------------------------------------------------------------------
	// THE ENGINE'S OWN CONFIGURATION, read from a JSON file rather than spelled in
	// code.
	//
	// WHERE it is read from is the VspPaths service's business
	// (ResolveEngineConfigurationPath()): the file is "engine.json" in the
	// engine's Resource directory next to the executable.
	//
	// WHAT it carries is what the ENGINE owns, as opposed to what a run asks for:
	// the window the engine opens by default and the graphics backend it renders
	// with. The HOST's own file (launch.json) and the command line describe a
	// specific run and win over it, so engine.json is the standing configuration a
	// project ships and a run overrides.
	//
	// A member that is missing, of the wrong type or an empty string keeps the
	// built-in default and is counted; the file is reported as partially readable,
	// once, instead of a run failing over a typo. A file that cannot be read at all
	// leaves every default in place and says so. Nothing throws: every failure is
	// logged where it happens.
	// -------------------------------------------------------------------------
	class RUNTIME_API EngineConfiguration
	{
	public:
		// The numbers a run uses when neither this file nor the host names one.
		static constexpr uint32 k_nDefaultWindowWidth = 1280;
		static constexpr uint32 k_nDefaultWindowHeight = 720;
		static constexpr const char* k_pDefaultWindowTitle = "Vsp Engine";

		// The backend the engine renders with when the file names none. The only
		// backend the engine HAS is "vulkan"; the name is configuration so a second
		// one can be selected without a rebuild.
		static constexpr const char* k_pDefaultGraphicsBackend = "vulkan";

		// The number of sampled-image slots the bindless descriptor sets are
		// allocated with when the file names none: 0 means "ask the device", which
		// is what every ordinary run wants - the engine measures the device's own
		// limits and picks the largest of its three capacities they can hold
		// (4096, 8192 or 65535).
		//
		// A NON-ZERO value CAPS that choice, which is a DIAGNOSTIC: the smaller
		// sets are the same code path with fewer slots, and a run that forces one
		// is how that path is exercised on a device that would never choose it.
		// The value has to be one of the three capacities; anything else is refused
		// while the engine starts rather than quietly rounded.
		static constexpr uint32 k_nDefaultBindlessTextureCapacity = 0;

		// Reads the configuration from the given file. An empty path, or a file
		// that is not there, leaves every default in place and returns false.
		bool Load(const VspString& sConfigurationFilePath);

		// True once a configuration file was read.
		bool IsLoaded() const { return m_bIsLoaded; }

		// Where the configuration was read from; empty while it was not found.
		const VspString& GetConfigurationFilePath() const { return m_sConfigurationFilePath; }

		// -------- What the engine reads --------
		uint32 GetWindowWidth() const { return m_uWindowWidth; }
		uint32 GetWindowHeight() const { return m_uWindowHeight; }
		const VspString& GetWindowTitle() const { return m_sWindowTitle; }
		const VspString& GetGraphicsBackend() const { return m_sGraphicsBackend; }
		uint32 GetBindlessTextureCapacity() const { return m_uBindlessTextureCapacity; }

	private:
		// Applies the built-in defaults, so a run without a configuration file is
		// still a run.
		void ApplyDefaults();

		bool m_bIsLoaded = false;
		VspString m_sConfigurationFilePath;

		uint32 m_uWindowWidth = k_nDefaultWindowWidth;
		uint32 m_uWindowHeight = k_nDefaultWindowHeight;
		VspString m_sWindowTitle = k_pDefaultWindowTitle;
		VspString m_sGraphicsBackend = k_pDefaultGraphicsBackend;
		uint32 m_uBindlessTextureCapacity = k_nDefaultBindlessTextureCapacity;
	};
}
