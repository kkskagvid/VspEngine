#pragma once

#include "Core/Core.h"
#include "Core/String/VspString.h"
#include "Core/Templates/ArrayList.h"
#include "Core/Yaml/YamlValue.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Config
	// -------------------------------------------------------------------------
	// The engine's external configuration files, parsed and cached.
	//
	// THE RULE THIS CLASS EXISTS FOR: business values and strings do NOT live in
	// engine code. They live in YAML files next to the executable
	// (Resource/engine.yaml, VspPaths.yaml, ...), and the code reads them by
	// dotted key. A key that is missing is reported ONCE and answered with the
	// empty/zero value - there is no silent built-in fallback, so a deleted or
	// mistyped member cannot make the engine run with a value nobody chose.
	// Startup validates the REQUIRED keys (EngineSettings::Load) and refuses to
	// run when one is absent. A document that is not valid YAML is refused with
	// the LINE NUMBER of the mistake (Core/Yaml/YamlReader).
	//
	// Layout: one Config holds the parsed documents, addressed by FILE NAME
	// (e.g. "engine.yaml"). Keys are dotted paths into the document:
	//
	//     "window.width"            object member
	//     "graphics.backends[0]"    array element
	//     "physics.gravity[1]"      nested array
	//
	// The document format is the frozen subset in docs/Yaml-Configuration.md.
	// -------------------------------------------------------------------------
	class RUNTIME_API Config
	{
	public:
		// The process-wide configuration (owned by Core/EngineServices).
		static Config& Get();

		// Directory the file names are resolved against (the run's Resource
		// directory). Empty means paths are used as given.
		void SetDirectory(const VspString& sDirectory);
		const VspString& GetDirectory() const { return m_sDirectory; }

		// Loads <directory>/<fileName>, replacing a previously loaded copy.
		bool LoadFile(const VspString& sFileName, VspString& outErrorText);

		// Loads one file from an explicit path; sFileName is the key it is
		// stored under.
		bool LoadFileAtPath(const VspString& sFileName, const VspString& sFilePath, VspString& outErrorText);

		bool IsFileLoaded(const VspString& sFileName) const;
		VspString GetSourcePath(const VspString& sFileName) const;

		// -------- Queries (dotted key into a loaded file) --------
		bool Has(const VspString& sFileName, const char* pKey) const;

		VspString GetString(const VspString& sFileName, const char* pKey) const;
		int32 GetInt(const VspString& sFileName, const char* pKey) const;
		uint32 GetUInt32(const VspString& sFileName, const char* pKey) const;
		float GetFloat(const VspString& sFileName, const char* pKey) const;
		bool GetBool(const VspString& sFileName, const char* pKey) const;

		ArrayList<VspString> GetStringArray(const VspString& sFileName, const char* pKey) const;
		ArrayList<int32> GetIntArray(const VspString& sFileName, const char* pKey) const;
		ArrayList<float> GetFloatArray(const VspString& sFileName, const char* pKey) const;

		// Number of keys already reported as missing (diagnostics / tests).
		uint32 GetReportedMissingKeyCount() const { return static_cast<uint32>(m_ReportedMissingKeys.GetSize()); }

	private:
		friend class EngineServices;

		Config() = default;

		struct LoadedFile
		{
			VspString sFileName;
			VspString sSourcePath;
			YamlValue Root;
		};

		LoadedFile* FindFile(const VspString& sFileName);
		const LoadedFile* FindFile(const VspString& sFileName) const;
		const YamlValue* FindValue(const VspString& sFileName, const char* pKey) const;
		void ReportMissing(const VspString& sFileName, const char* pKey) const;

		VspString m_sDirectory;
		ArrayList<LoadedFile> m_Files;
		mutable ArrayList<VspString> m_ReportedMissingKeys;
	};
}
