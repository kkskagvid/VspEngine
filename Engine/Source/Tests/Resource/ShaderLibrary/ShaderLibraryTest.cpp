// Moved from Engine/Source/Runtime/Resource/Src/ShaderLibrary.cpp so test code lives under Engine/Source/Tests.
#include <cmath>
#include <cstring>
#include <vector>
#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"
#include "Core/Logging/Log.h"
#include "Core/FileSystem.h"
#include "Core/PlatformMisc.h"
#include "Core/VsfoFormat.h"
#include "Resource/ShaderLibrary.h"
#include "Resource/Scene/Scene.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "ShaderLibraryTests";

	// -------------------------------------------------------------------------
	// Self-test (M-08)
	// -------------------------------------------------------------------------

	namespace
	{
		// Appends one line to the self-test report and counts it.
		void AppendShaderSelfTestCheck(
			String& outReport,
			bool bHasPassed,
			const char* pDescription,
			int32& nCheckCount,
			int32& nFailedCheckCount)
		{
			++nCheckCount;
			if (!bHasPassed)
			{
				++nFailedCheckCount;
			}

			outReport.Append(bHasPassed ? "  [PASS] " : "  [FAIL] ");
			outReport.Append(pDescription);
			outReport.Append("\n");
		}

		// Writes a ONE-MODULE synthetic .vsfo the lifetime checks can load: a header,
		// one index entry, a five-word SPIR-V module with an empty reflection record,
		// and the metadata JSON naming the shader. It exists so the contract is
		// answered by the real loader without needing the compiler or a build
		// artifact in the run directory.
		bool WriteSelfTestShaderContainer(
			const String& sFilePath,
			const char* pContainerName,
			uint32 uRenderQueue,
			uint32 uSpirvMagic = 0x07230203u)
		{
			char sMetadataJson[256] = {};
			std::snprintf(sMetadataJson, sizeof(sMetadataJson),
				"{\"name\":\"%s\",\"renderQueue\":%u}", pContainerName, uRenderQueue);
			const uint32 uMetadataByteSize = static_cast<uint32>(std::strlen(sMetadataJson));

			const uint32 uIndexTableByteOffset = Vsfo::AlignUp(static_cast<uint32>(sizeof(Vsfo::Header)));
			const uint32 uIndexTableByteSize = static_cast<uint32>(sizeof(Vsfo::IndexEntry));
			const uint32 uDataSegmentByteOffset = Vsfo::AlignUp(uIndexTableByteOffset + uIndexTableByteSize);

			const uint32 uSpirvByteSize = 5u * static_cast<uint32>(sizeof(uint32));
			const uint32 uReflectionByteSize = static_cast<uint32>(sizeof(Vsfo::ReflectionHeader));
			const uint32 uDataSegmentByteSize = uSpirvByteSize + uReflectionByteSize;
			const uint32 uMetadataByteOffset = Vsfo::AlignUp(uDataSegmentByteOffset + uDataSegmentByteSize);
			const uint32 uTotalByteSize = uMetadataByteOffset + uMetadataByteSize;

			std::vector<uint8> bytes(uTotalByteSize, 0);

			Vsfo::Header header = {};
			header.uMagic = static_cast<uint32>(Vsfo::k_nMagic);
			header.uVersion = static_cast<uint32>(Vsfo::k_nVersionMajor);
			header.uHeaderByteSize = static_cast<uint32>(sizeof(Vsfo::Header));
			header.uEntryCount = 1u;
			header.uIndexTableByteOffset = uIndexTableByteOffset;
			header.uIndexTableByteSize = uIndexTableByteSize;
			header.uDataSegmentByteOffset = uDataSegmentByteOffset;
			header.uDataSegmentByteSize = uDataSegmentByteSize;
			header.uMetadataByteOffset = uMetadataByteOffset;
			header.uMetadataByteSize = uMetadataByteSize;
			header.uTotalByteSize = uTotalByteSize;
			header.uVersionMinor = static_cast<uint16>(Vsfo::k_nVersionMinor);
			header.uFlags = 0u;
			std::memcpy(bytes.data(), &header, sizeof(header));

			Vsfo::IndexEntry indexEntry = {};
			indexEntry.uStageIndex = static_cast<uint32>(Vsfo::k_nStageVertex);
			indexEntry.uVariantIndex = 0u;
			indexEntry.uPassIndex = 0u;
			indexEntry.uSpirvByteOffset = 0u;
			indexEntry.uSpirvByteSize = uSpirvByteSize;
			indexEntry.uReflectionByteOffset = uSpirvByteSize;
			indexEntry.uReflectionByteSize = uReflectionByteSize;
			std::snprintf(indexEntry.StageName, sizeof(indexEntry.StageName), "vertex");
			std::snprintf(indexEntry.EntryPointName, sizeof(indexEntry.EntryPointName), "PassVertex");
			std::snprintf(indexEntry.PassName, sizeof(indexEntry.PassName), "Pass0");
			std::memcpy(bytes.data() + uIndexTableByteOffset, &indexEntry, sizeof(indexEntry));

			// One SPIR-V module: the magic number (or a caller-supplied wrong one, for
			// the failure-path check) and a minimal header. Its reflection record is all
			// zeros, which is "no inputs, no outputs, no bindings" - the engine has
			// nothing to reject in it.
			const uint32 aSpirvWords[5] = { uSpirvMagic, 0x00010000u, 0u, 0u, 0u };
			std::memcpy(bytes.data() + uDataSegmentByteOffset, aSpirvWords, uSpirvByteSize);

			std::memcpy(bytes.data() + uMetadataByteOffset, sMetadataJson, uMetadataByteSize);

			return FileSystem::WriteFileBytes(sFilePath, bytes.data(), bytes.size());
		}
	}

	int32 RunShaderLibrarySelfTest(char* pOutUtf8, int32 nCapacityBytes)
	{
		if (pOutUtf8 == nullptr || nCapacityBytes <= 0)
		{
			LOG_ERROR(kLogTag, "RunShaderLibrarySelfTest: a buffer of {} byte(s) cannot receive the report.", nCapacityBytes);
			return -1;
		}

		ShaderLibrary& library = ShaderLibrary::Get();
		Scene& scene = Scene::Get();
		String sReport;
		int32 nCheckCount = 0;
		int32 nFailedCheckCount = 0;

		auto finishReport = [&]() -> int32
		{
			sReport.Append(VspFormat::Format("SUMMARY: {} of {} check(s) passed\n", nCheckCount - nFailedCheckCount, nCheckCount));

			const size_t nReportByteCount = sReport.GetByteLength();
			if (static_cast<size_t>(nCapacityBytes) <= nReportByteCount)
			{
				LOG_ERROR(kLogTag, "RunShaderLibrarySelfTest: the report needs {} byte(s); the buffer holds {}.",
					nReportByteCount + 1u, nCapacityBytes);
				return -1;
			}

			std::memcpy(pOutUtf8, sReport.GetData(), nReportByteCount);
			pOutUtf8[nReportByteCount] = '\0';
			return nFailedCheckCount;
		};

		const uint32 uLiveShadersBefore = scene.GetLiveShaderCount();
		const uint32 uCacheEntriesBefore = library.GetLoadedShaderCount();

		// ---- A failed load loop must not leak a scene slot ----
		bool bMissingLoopReported = true;
		for (uint32 uAttempt = 0u; uAttempt < 16u; ++uAttempt)
		{
			String sErrorText;
			const String sMissingName = VspFormat::Format("ShaderLibrarySelfTest_Missing_{}", uAttempt);
			if (library.LoadShader(sMissingName, sErrorText) != k_nInvalidObjectHandle || sErrorText.IsEmpty())
			{
				bMissingLoopReported = false;
			}
		}
		AppendShaderSelfTestCheck(sReport,
			bMissingLoopReported && scene.GetLiveShaderCount() == uLiveShadersBefore,
			"a loop of failed loads reports why and leaves the live shader count flat",
			nCheckCount, nFailedCheckCount);

		// ---- Unknown handles are answered, not crashed on ----
		AppendShaderSelfTestCheck(sReport,
			!library.DestroyShader(k_nInvalidObjectHandle) &&
			!library.InvalidateShader("ShaderLibrarySelfTest_Missing_0"),
			"destroying or forgetting an unknown shader is refused instead of crashing",
			nCheckCount, nFailedCheckCount);

		// ---- A real container: load / destroy / load, and a changed-asset reload ----
		// The directory is ABSOLUTE on purpose: VspPathBuilder treats a relative base as
		// root-relative on Windows, so a relative self-test directory would be written
		// one place and read from another. Building it from the executable directory is
		// also where a run keeps its Shaders folder.
		const String sPreviousDirectory = library.GetShaderDirectory();
		const String sSelfTestDirectory = VspFormat::Format(
			"{}/ShaderLibrarySelfTest", PlatformMisc::GetExecutableDirectoryPath().GetData());
		FileSystem::CreateDirectory(sSelfTestDirectory);
		const String sContainerFilePath = VspFormat::Format("{}/First.vsfo", sSelfTestDirectory.GetData());
		library.SetShaderDirectory(sSelfTestDirectory);

		const bool bContainerWritten = WriteSelfTestShaderContainer(sContainerFilePath, "SelfTest/Shader", 2000u);
		AppendShaderSelfTestCheck(sReport, bContainerWritten,
			"the self-test could write a synthetic shader container", nCheckCount, nFailedCheckCount);

		if (bContainerWritten)
		{
			String sErrorText;

			const NativeObjectHandle uFirstHandle = library.LoadShader("First.vsfo", sErrorText);
			if (uFirstHandle == k_nInvalidObjectHandle)
			{
				// A self-test that fails silently is only half a diagnostic: say WHY the
				// real loader refused the synthetic container.
				LOG_ERROR(kLogTag, "RunShaderLibrarySelfTest: the synthetic container '{}' failed to load: {}",
					sContainerFilePath.GetData(), sErrorText.GetData());
			}
			const Shader* pFirstShader = scene.FindShader(uFirstHandle);
			AppendShaderSelfTestCheck(sReport,
				uFirstHandle != k_nInvalidObjectHandle && pFirstShader != nullptr &&
				pFirstShader->GetShaderName().Equals("SelfTest/Shader") &&
				library.GetLoadedShaderCount() == uCacheEntriesBefore + 1u,
				"a valid container loads into one scene shader named by the CONTAINER, not the file name",
				nCheckCount, nFailedCheckCount);

			// The cache is keyed by BOTH names: loading by file name or by the name the
			// container carries is the same asset, not a second scene object.
			const NativeObjectHandle uByFileNameHandle = library.LoadShader("First.vsfo", sErrorText);
			const NativeObjectHandle uByContainerNameHandle = library.LoadShader("SelfTest/Shader", sErrorText);
			AppendShaderSelfTestCheck(sReport,
				uByFileNameHandle == uFirstHandle && uByContainerNameHandle == uFirstHandle &&
				library.GetLoadedShaderCount() == uCacheEntriesBefore + 1u,
				"a second load, by file name or by container name, returns the SAME scene shader",
				nCheckCount, nFailedCheckCount);

			// Destroy then load: the slot is recycled, and the generation makes the new
			// handle distinct (the old one stops resolving).
			AppendShaderSelfTestCheck(sReport,
				library.DestroyShader(uFirstHandle) &&
				scene.FindShader(uFirstHandle) == nullptr &&
				library.GetLoadedShaderCount() == uCacheEntriesBefore,
				"the library destroy releases the scene shader and its cache entry",
				nCheckCount, nFailedCheckCount);

			const NativeObjectHandle uReloadedHandle = library.LoadShader("First.vsfo", sErrorText);
			AppendShaderSelfTestCheck(sReport,
				uReloadedHandle != k_nInvalidObjectHandle && uReloadedHandle != uFirstHandle,
				"load/destroy/load produces two DISTINCT shader handles",
				nCheckCount, nFailedCheckCount);

			// Change the asset on disk and reload it: the new metadata (render queue) is
			// what the caller must get, not the stale cached shader.
			const bool bContainerChanged = WriteSelfTestShaderContainer(sContainerFilePath, "SelfTest/Shader", 3000u);
			const NativeObjectHandle uChangedHandle = library.ReloadShader("First.vsfo", sErrorText);
			const Shader* pChangedShader = scene.FindShader(uChangedHandle);
			AppendShaderSelfTestCheck(sReport,
				bContainerChanged && uChangedHandle != k_nInvalidObjectHandle && uChangedHandle != uReloadedHandle &&
				pChangedShader != nullptr && pChangedShader->GetRenderQueue() == 3000u &&
				library.GetLoadedShaderCount() == uCacheEntriesBefore + 1u,
				"reloading a changed .vsfo produces NEW metadata instead of the stale cached one",
				nCheckCount, nFailedCheckCount);

			// ---- The failure path that used to leak a scene slot ----
			// A container that loads but whose module is rejected is exactly the M-08
			// leak: the scene shader has already been created when the loader fails.
			// Repeating it must leave the live count flat, which is what proves every
			// failure path releases what it created.
			const String sBrokenContainerFilePath =
				VspFormat::Format("{}/Broken.vsfo", sSelfTestDirectory.GetData());
			const bool bBrokenContainerWritten =
				WriteSelfTestShaderContainer(sBrokenContainerFilePath, "SelfTest/Broken", 2000u, 0xDEADBEEFu);

			bool bBrokenLoopReported = true;
			const uint32 uLiveShadersBeforeBrokenLoop = scene.GetLiveShaderCount();
			for (uint32 uAttempt = 0u; uAttempt < 8u; ++uAttempt)
			{
				String sBrokenErrorText;
				const NativeObjectHandle uBrokenHandle = library.LoadShader("Broken.vsfo", sBrokenErrorText);
				if (uBrokenHandle != k_nInvalidObjectHandle || sBrokenErrorText.IsEmpty())
				{
					LOG_ERROR(kLogTag, "RunShaderLibrarySelfTest: the deliberately broken container was not rejected (handle {}, reason '{}').",
						static_cast<uint32>(uBrokenHandle), sBrokenErrorText.GetData());
					bBrokenLoopReported = false;
				}
			}
			AppendShaderSelfTestCheck(sReport,
				bBrokenContainerWritten && bBrokenLoopReported &&
				scene.GetLiveShaderCount() == uLiveShadersBeforeBrokenLoop &&
				library.GetLoadedShaderCount() == uCacheEntriesBefore + 1u,
				"a container whose module is rejected releases the scene shader it created (flat live count)",
				nCheckCount, nFailedCheckCount);
			FileSystem::DeleteFile(sBrokenContainerFilePath);

			// ClearCache destroys the SCENE shaders, not just the name map - only when
			// the scene has no other shaders, so the check cannot disturb a run.
			if (uLiveShadersBefore == 0u)
			{
				library.ClearCache();
				AppendShaderSelfTestCheck(sReport,
					library.GetLoadedShaderCount() == 0u && scene.GetLiveShaderCount() == uLiveShadersBefore,
					"ClearCache destroys the scene shaders it cached instead of only clearing the map",
					nCheckCount, nFailedCheckCount);
			}
			else
			{
				library.DestroyShader(uChangedHandle);
				sReport.Append("  [SKIP] ClearCache check: the scene already had shaders loaded\n");
			}
		}

		FileSystem::DeleteFile(sContainerFilePath);
		library.SetShaderDirectory(sPreviousDirectory);

		AppendShaderSelfTestCheck(sReport,
			scene.GetLiveShaderCount() == uLiveShadersBefore,
			"the shader-lifetime self-test left the live shader count where it found it",
			nCheckCount, nFailedCheckCount);

		return finishReport();
	}
}
