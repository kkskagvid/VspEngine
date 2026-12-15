#pragma once

#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/Templates/ArrayList.h"
#include "Core/Yaml/YamlValue.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Config
	// -------------------------------------------------------------------------
	// The engine's external configuration files, parsed and cached.
	//
	// Keys can address nested members and array entries, such as assemblies[0].
	class RUNTIME_API Config
	{
	public:
		// The process-wide configuration (owned by Core/EngineServices).
		static Config& Get();

		// Directory the file names are resolved against (the run's Resource
		// directory). Empty means paths are used as given.
		void SetDirectory(const String& sDirectory);
		const String& GetDirectory() const { return m_sDirectory; }

		// Loads <directory>/<fileName>, replacing a previously loaded copy.
		bool LoadFile(const String& sFileName, String& outErrorText);

		// Loads one file from an explicit path; sFileName is the key it is
		// stored under.
		bool LoadFileAtPath(const String& sFileName, const String& sFilePath, String& outErrorText);

		// Register an in-memory document with the same lookup rules as a file.
		void SetDocument(const String& sFileName, const YamlValue& root, const String& sSourcePath = String());
		bool IsFileLoaded(const String& sFileName) const;
		String GetSourcePath(const String& sFileName) const;

		// -------- Queries (dotted key into a loaded file) --------
		bool Has(const String& sFileName, const char* pKey) const;

		String GetString(const String& sFileName, const char* pKey) const;
		int32 GetInt(const String& sFileName, const char* pKey) const;
		uint32 GetUInt32(const String& sFileName, const char* pKey) const;
		float GetFloat(const String& sFileName, const char* pKey) const;
		bool GetBool(const String& sFileName, const char* pKey) const;

		ArrayList<String> GetStringArray(const String& sFileName, const char* pKey) const;
		ArrayList<int32> GetIntArray(const String& sFileName, const char* pKey) const;
		ArrayList<float> GetFloatArray(const String& sFileName, const char* pKey) const;

		// Number of keys already reported as missing (diagnostics / tests).
		uint32 GetReportedMissingKeyCount() const { return static_cast<uint32>(m_ReportedMissingKeys.GetSize()); }

	private:
		friend class EngineServices;

		Config() = default;

		struct LoadedFile
		{
			String sFileName;
			String sSourcePath;
			YamlValue Root;
		};

		LoadedFile* FindFile(const String& sFileName);
		const LoadedFile* FindFile(const String& sFileName) const;
		const YamlValue* FindValue(const String& sFileName, const char* pKey) const;
		void ReportMissing(const String& sFileName, const char* pKey) const;

		String m_sDirectory;
		ArrayList<LoadedFile> m_Files;
		mutable ArrayList<String> m_ReportedMissingKeys;
	};
}
