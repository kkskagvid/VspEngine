#include "RuntimePCH.h"

#include <algorithm>

#include "Common/PlatformMisc.h"
#include "Common/VspPathBuilder.h"
#include "Common/VspPaths.h"
#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/EngineServices.h"
#include "Core/Text/TextSystem.h"

#if VSP_PLATFORM_WINDOWS
	#define WIN32_LEAN_AND_MEAN
	#include <Windows.h>

	// Windows.h maps the GDI font functions onto their W/A variants with macros,
	// and CreateFontW would rename TextSystem::CreateFont with it.
	#undef CreateFont
#endif

// -------------------------------------------------------------------------
// TextSystem
// -------------------------------------------------------------------------
// The engine's text service: it owns the loaded fonts, hands one stable,
// 1-based handle to each of them and decides which font an interface starts
// with.
//
// Design decisions worth knowing:
//   * Handles are 1-based and never reused (0 always means "invalid"), while
//     the slots holding the fonts are recycled: a released slot is marked dead
//     and the next font takes it. The handle lives inside its slot, so FindFont
//     validates a handle by comparing it and never trusts a slot position.
//   * CreateDefaultFont probes the font files shipped next to the executable
//     first - alphabetically, so the choice is reproducible - and the
//     well-known Windows system fonts afterwards.
//   * Finding no font at all is not something the engine can repair, so it is
//     logged and reported as handle 0; a UI has to cope without text. Nothing
//     here throws.
// -------------------------------------------------------------------------

namespace Vsp
{
	static constexpr const char* kLogTag = "TextSystem";

	// Directory the PLATFORM keeps its own typefaces in, inside the Windows
	// directory. Which NAMES are probed there is configuration; the directory
	// itself is the platform's, so it is named where the platform is known.
	static constexpr const char* k_pSystemFontDirectoryName = "Fonts";

	// The typefaces a run may ship and the well-known system fonts it falls back
	// to are CONFIGURATION, not code: VspPaths holds the directory name, the
	// directories tried, the extensions a font file may have and the names probed
	// in order (see Common/VspPaths.h).

	namespace
	{
		// Compares two font file paths ordinally, which for file names of the
		// same directory is plain alphabetical order.
		bool CompareFontFilePaths(const VspString& sLeftPath, const VspString& sRightPath)
		{
			return sLeftPath.CompareTo(sRightPath) < 0;
		}

#if VSP_PLATFORM_WINDOWS
		// Lowercases one ASCII byte; a font file name is ASCII in practice, and
		// anything else simply does not match an extension.
		char ToLowerAscii(char cCharacter)
		{
			return (cCharacter >= 'A' && cCharacter <= 'Z') ? static_cast<char>(cCharacter - 'A' + 'a') : cCharacter;
		}

		// True when the path ends in one of the configured font extensions, in any
		// case: a shipped file may well be called "MyFont.TTF".
		bool HasFontFileExtension(const VspString& sFilePath)
		{
			const ArrayList<VspString>& extensions = VspPaths::Get().GetFontFileExtensions();
			for (size_t nExtensionIndex = 0; nExtensionIndex < extensions.GetSize(); ++nExtensionIndex)
			{
				const VspString& sExtension = extensions[nExtensionIndex];
				const size_t nExtensionByteCount = sExtension.GetByteLength();
				const size_t nFilePathByteCount = sFilePath.GetByteLength();
				if (nExtensionByteCount == 0 || nFilePathByteCount < nExtensionByteCount)
				{
					continue;
				}

				const char* pFileExtension = sFilePath.GetData() + (nFilePathByteCount - nExtensionByteCount);
				bool bMatches = true;
				for (size_t nByteIndex = 0; nByteIndex < nExtensionByteCount; ++nByteIndex)
				{
					if (ToLowerAscii(pFileExtension[nByteIndex]) != ToLowerAscii(sExtension.GetData()[nByteIndex]))
					{
						bMatches = false;
						break;
					}
				}
				if (bMatches)
				{
					return true;
				}
			}
			return false;
		}

		// Collects every font file of a directory, in no particular order (the
		// caller sorts them). A directory that does not exist - the usual case,
		// because a game only ships Fonts when it wants its own typeface - simply
		// collects nothing.
		void CollectFontFilePaths(const VspString& sDirectoryPath, ArrayList<VspString>& outFontFilePaths)
		{
			const VspString sSearchPatternText = VspPathBuilder(sDirectoryPath).ToPathWith("*");
			const ArrayList<wchar_t> sSearchPattern = sSearchPatternText.ToWideText();

			WIN32_FIND_DATAW findData = {};
			HANDLE hFindFile = ::FindFirstFileW(sSearchPattern.GetData(), &findData);
			if (hFindFile == INVALID_HANDLE_VALUE)
			{
				return;
			}

			do
			{
				if ((findData.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
				{
					continue;
				}

				const VspString sFontFilePath =
					VspPathBuilder(sDirectoryPath).ToPathWith(VspString(findData.cFileName));
				if (HasFontFileExtension(sFontFilePath))
				{
					outFontFilePaths.Add(sFontFilePath);
				}
			} while (::FindNextFileW(hFindFile, &findData) != 0);

			::FindClose(hFindFile);
		}
#endif
	}

	TextSystem& TextSystem::Get()
	{
		// The registry owns this service: it is created here on first use,
		// reports a lookup from any thread but the one that created it, and is
		// destroyed explicitly by EngineServices::ShutdownAll().
		return EngineServices::GetService<TextSystem>("TextSystem");
	}

	// -------------------------------------------------------------------------
	// Creation
	// -------------------------------------------------------------------------

	uint32 TextSystem::CreateFont(const VspString& sFilePathUtf8, float fPixelSize)
	{
		// A released slot is reused before the table grows: a UI creates and
		// destroys fonts as its screens come and go.
		FontEntry* pEntry = nullptr;
		for (size_t nSlotIndex = 0; nSlotIndex < m_Fonts.GetSize(); ++nSlotIndex)
		{
			if (!m_Fonts[nSlotIndex].bIsAlive)
			{
				pEntry = &m_Fonts[nSlotIndex];
				break;
			}
		}
		if (pEntry == nullptr)
		{
			pEntry = &m_Fonts.Emplace();
		}

		if (!pEntry->Face.LoadFromFile(sFilePathUtf8, fPixelSize))
		{
			// LoadFromFile has logged the reason. The slot stays released, so
			// the handle a caller never received cannot address a dead font.
			pEntry->Face.Unload();
			pEntry->uHandle = 0;
			pEntry->bIsAlive = false;
			return 0;
		}

		// Handles only ever go up, so a handle whose font was destroyed never
		// resolves again - it is not handed to a later font either.
		pEntry->uHandle = m_uNextHandle++;
		pEntry->bIsAlive = true;

		LOG_DEBUG(kLogTag, "Font '{}' was created with handle {} at {} px.",
			pEntry->Face.GetSourcePath().GetData(), pEntry->uHandle, pEntry->Face.GetPixelSize());
		return pEntry->uHandle;
	}

	uint32 TextSystem::CreateFontFromMemory(const void* pFontData, size_t nByteCount, float fPixelSize)
	{
		FontEntry* pEntry = nullptr;
		for (size_t nSlotIndex = 0; nSlotIndex < m_Fonts.GetSize(); ++nSlotIndex)
		{
			if (!m_Fonts[nSlotIndex].bIsAlive)
			{
				pEntry = &m_Fonts[nSlotIndex];
				break;
			}
		}
		if (pEntry == nullptr)
		{
			pEntry = &m_Fonts.Emplace();
		}

		if (!pEntry->Face.LoadFromMemory(pFontData, nByteCount, fPixelSize))
		{
			// LoadFromMemory has logged the reason; the slot stays released.
			pEntry->Face.Unload();
			pEntry->uHandle = 0;
			pEntry->bIsAlive = false;
			return 0;
		}

		pEntry->uHandle = m_uNextHandle++;
		pEntry->bIsAlive = true;

		LOG_DEBUG(kLogTag, "A font of {} byte(s) was created with handle {} at {} px.",
			nByteCount, pEntry->uHandle, pEntry->Face.GetPixelSize());
		return pEntry->uHandle;
	}

	uint32 TextSystem::CreateDefaultFont(float fPixelSize)
	{
		const VspPaths& paths = VspPaths::Get();

		// Every directory a shipped typeface may live in, in the order the
		// configuration gives them, and the first font file of the first one that
		// holds any wins: it is the typeface the project picked for its interface.
		ArrayList<VspString> fontFilePaths;
#if VSP_PLATFORM_WINDOWS
		{
			VspPathBuilder shippedDirectory(paths.ResolveFontDirectory());
			CollectFontFilePaths(shippedDirectory.ToPath(), fontFilePaths);

			// A project may keep its typefaces outside the run directory - the
			// repository's own Resources/Fonts among the candidates - so every
			// configured directory is probed before the system fonts are.
			if (fontFilePaths.IsEmpty())
			{
				const ArrayList<VspString>& candidateDirectories = paths.GetFontDirectoryCandidates();
				for (size_t nDirectoryIndex = 0;
					nDirectoryIndex < candidateDirectories.GetSize() && fontFilePaths.IsEmpty();
					++nDirectoryIndex)
				{
					// A candidate is resolved the way an asset is: beside the
					// executable first, then under the engine root - so a project
					// that keeps its typefaces in the repository finds them whether
					// the run is staged or started out of the build tree.
					CollectFontFilePaths(paths.ResolveExisting(candidateDirectories[nDirectoryIndex], true), fontFilePaths);
				}
			}
		}
#endif

		// Every candidate is collected before one is tried, because the file
		// system hands directory entries out in no particular order and "the
		// first font in the Fonts directory" has to mean the same file on every
		// run.
		if (fontFilePaths.GetSize() > 1)
		{
			std::sort(fontFilePaths.GetData(), fontFilePaths.GetData() + fontFilePaths.GetSize(), CompareFontFilePaths);
		}

		for (size_t nFontIndex = 0; nFontIndex < fontFilePaths.GetSize(); ++nFontIndex)
		{
			const uint32 uFontHandle = CreateFont(fontFilePaths[nFontIndex], fPixelSize);
			if (uFontHandle != 0)
			{
				LOG_INFO(kLogTag, "The default font is '{}'.", fontFilePaths[nFontIndex].GetData());
				return uFontHandle;
			}
		}

		// 2. Otherwise the well-known system fonts, probed in a fixed order so
		//    the choice does not depend on the machine either. The order matters
		//    more than it looks: a font is chosen once for the whole interface,
		//    and a face that has no glyph for a character draws the .notdef box
		//    for it - which is why the CJK-capable faces come first, as they also
		//    carry the full Latin set.
#if VSP_PLATFORM_WINDOWS
		char sWindowsDirectoryBuffer[MAX_PATH] = {};
		if (PlatformMisc::GetEnvironmentVariableValue("WINDIR", sWindowsDirectoryBuffer, MAX_PATH) > 0)
		{
			// The system font directory is the platform's ("%WINDIR%\Fonts"), and
			// the names probed inside it are configuration.
			VspPathBuilder sSystemFontDirectory(sWindowsDirectoryBuffer);
			sSystemFontDirectory.Append(k_pSystemFontDirectoryName);

			const ArrayList<VspString>& systemFontFileNames = paths.GetSystemFontFileNames();
			for (size_t nFontNameIndex = 0; nFontNameIndex < systemFontFileNames.GetSize(); ++nFontNameIndex)
			{
				const VspString sFontFilePath = sSystemFontDirectory.ToPathWith(systemFontFileNames[nFontNameIndex]);
				if (!PlatformMisc::DoesFileExist(sFontFilePath))
				{
					continue;
				}

				const uint32 uFontHandle = CreateFont(sFontFilePath, fPixelSize);
				if (uFontHandle != 0)
				{
					LOG_INFO(kLogTag, "The default font is '{}'.", sFontFilePath.GetData());
					return uFontHandle;
				}
			}
		}
#endif

		// Not fatal: an interface without text still runs, so the caller decides
		// what to do about it.
		LOG_INFO(kLogTag, "No font was found in '{}' or in the system font directory.",
			paths.ResolveFontDirectory().GetData());
		return 0;
	}

	// -------------------------------------------------------------------------
	// Lookup and release
	// -------------------------------------------------------------------------

	bool TextSystem::DestroyFont(uint32 uFontHandle)
	{
		if (uFontHandle == 0)
		{
			VSP_RETURN_EMPTY(false, kLogTag, "Font handle 0 does not address a live font.");
		}

		for (size_t nSlotIndex = 0; nSlotIndex < m_Fonts.GetSize(); ++nSlotIndex)
		{
			FontEntry& Entry = m_Fonts[nSlotIndex];
			if (Entry.bIsAlive && Entry.uHandle == uFontHandle)
			{
				Entry.Face.Unload();

				// The slot is free again, but the handle is retired: it must not
				// address whatever font takes the slot next.
				Entry.uHandle = 0;
				Entry.bIsAlive = false;
				return true;
			}
		}

		VSP_RETURN_EMPTY(false, kLogTag, "Font handle {} does not address a live font.", uFontHandle);
	}

	Font* TextSystem::FindFont(uint32 uFontHandle)
	{
		if (uFontHandle == 0)
		{
			return nullptr;
		}

		for (size_t nSlotIndex = 0; nSlotIndex < m_Fonts.GetSize(); ++nSlotIndex)
		{
			FontEntry& Entry = m_Fonts[nSlotIndex];
			if (Entry.bIsAlive && Entry.uHandle == uFontHandle)
			{
				return &Entry.Face;
			}
		}
		return nullptr;
	}

	const Font* TextSystem::FindFont(uint32 uFontHandle) const
	{
		if (uFontHandle == 0)
		{
			return nullptr;
		}

		for (size_t nSlotIndex = 0; nSlotIndex < m_Fonts.GetSize(); ++nSlotIndex)
		{
			const FontEntry& Entry = m_Fonts[nSlotIndex];
			if (Entry.bIsAlive && Entry.uHandle == uFontHandle)
			{
				return &Entry.Face;
			}
		}
		return nullptr;
	}

	uint32 TextSystem::GetLiveFontCount() const
	{
		uint32 nLiveFontCount = 0;
		for (size_t nSlotIndex = 0; nSlotIndex < m_Fonts.GetSize(); ++nSlotIndex)
		{
			if (m_Fonts[nSlotIndex].bIsAlive)
			{
				++nLiveFontCount;
			}
		}
		return nLiveFontCount;
	}

	void TextSystem::Clear()
	{
		for (size_t nSlotIndex = 0; nSlotIndex < m_Fonts.GetSize(); ++nSlotIndex)
		{
			m_Fonts[nSlotIndex].Face.Unload();
			m_Fonts[nSlotIndex].uHandle = 0;
			m_Fonts[nSlotIndex].bIsAlive = false;
		}

		// The table itself is kept: its slots are reused, and the handles that
		// were already handed out keep addressing nothing.
	}
}
