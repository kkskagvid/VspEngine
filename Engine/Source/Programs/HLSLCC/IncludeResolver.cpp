#include "IncludeResolver.h"

#include <cctype>
#include <cstdio>
#include <cstring>

#include "FilePathUtility.h"

namespace Hlslcc
{
	namespace
	{
		// Reads a whole file. Returns false when it cannot be read, and prints
		// nothing: the caller names the file in the message it reports.
		bool ReadWholeFile(const std::string& sFilePath, std::string& outText)
		{
			std::FILE* pFile = nullptr;
#if defined(_MSC_VER)
			if (fopen_s(&pFile, sFilePath.c_str(), "rb") != 0)
			{
				pFile = nullptr;
			}
#else
			pFile = std::fopen(sFilePath.c_str(), "rb");
#endif
			if (pFile == nullptr)
			{
				return false;
			}

			outText.clear();
			char sBuffer[8192];
			size_t nReadByteCount = 0;
			while ((nReadByteCount = std::fread(sBuffer, 1, sizeof(sBuffer), pFile)) > 0)
			{
				outText.append(sBuffer, nReadByteCount);
			}

			std::fclose(pFile);
			return true;
		}

		// Case-insensitive path comparison: a Windows path is case-insensitive, so
		// a cycle spelled with a different case is still a cycle.
		bool ArePathsEqual(const std::string& sLeftPath, const std::string& sRightPath)
		{
			if (sLeftPath.size() != sRightPath.size())
			{
				return false;
			}
			for (size_t nIndex = 0; nIndex < sLeftPath.size(); ++nIndex)
			{
				const char cLeft = static_cast<char>(std::tolower(static_cast<unsigned char>(sLeftPath[nIndex])));
				const char cRight = static_cast<char>(std::tolower(static_cast<unsigned char>(sRightPath[nIndex])));
				if (cLeft != cRight)
				{
					return false;
				}
			}
			return true;
		}

		bool IsWhitespace(char cCharacter)
		{
			return std::isspace(static_cast<unsigned char>(cCharacter)) != 0;
		}

		bool IsIdentifierCharacter(char cCharacter)
		{
			return std::isalnum(static_cast<unsigned char>(cCharacter)) != 0 || cCharacter == '_';
		}

		// One "#include ..." directive of a line.
		struct IncludeDirective
		{
			bool bIsQuoted = false;
			std::string Name;
		};

		// Reads "#include \"name\"" / "#include <name>" out of a line whose first
		// non-whitespace character is '#'. Returns false for every other directive.
		bool ParseIncludeDirective(const std::string& sLine, IncludeDirective& outDirective)
		{
			outDirective = IncludeDirective();

			size_t nCursor = 0;
			while (nCursor < sLine.size() && (sLine[nCursor] == ' ' || sLine[nCursor] == '\t'))
			{
				++nCursor;
			}
			if (nCursor >= sLine.size() || sLine[nCursor] != '#')
			{
				return false;
			}
			++nCursor;
			while (nCursor < sLine.size() && (sLine[nCursor] == ' ' || sLine[nCursor] == '\t'))
			{
				++nCursor;
			}

			const char* pKeyword = "include";
			const size_t nKeywordLength = std::strlen(pKeyword);
			if (sLine.compare(nCursor, nKeywordLength, pKeyword) != 0)
			{
				return false;
			}
			nCursor += nKeywordLength;

			// "include" has to stand on its own, not as part of a longer word.
			if (nCursor < sLine.size() && IsIdentifierCharacter(sLine[nCursor]))
			{
				return false;
			}

			while (nCursor < sLine.size() && (sLine[nCursor] == ' ' || sLine[nCursor] == '\t'))
			{
				++nCursor;
			}
			if (nCursor >= sLine.size())
			{
				return false;
			}

			const char cOpenCharacter = sLine[nCursor];
			const char cCloseCharacter = (cOpenCharacter == '"') ? '"' : ((cOpenCharacter == '<') ? '>' : '\0');
			if (cCloseCharacter == '\0')
			{
				return false;
			}
			++nCursor;

			const size_t nNameStartOffset = nCursor;
			while (nCursor < sLine.size() && sLine[nCursor] != cCloseCharacter)
			{
				++nCursor;
			}
			if (nCursor >= sLine.size() || nCursor == nNameStartOffset)
			{
				return false;
			}

			outDirective.bIsQuoted = (cOpenCharacter == '"');
			outDirective.Name = sLine.substr(nNameStartOffset, nCursor - nNameStartOffset);
			return true;
		}

		// Walks one line and updates the block-comment state, so an #include
		// written inside a /* ... */ block is never read as a directive.
		void UpdateBlockCommentState(const std::string& sLine, bool& bInBlockComment)
		{
			size_t nCursor = 0;
			bool bInLineComment = false;
			bool bInString = false;

			while (nCursor < sLine.size())
			{
				const char cCharacter = sLine[nCursor];
				const char cNextCharacter = (nCursor + 1 < sLine.size()) ? sLine[nCursor + 1] : '\0';

				if (bInBlockComment)
				{
					if (cCharacter == '*' && cNextCharacter == '/')
					{
						bInBlockComment = false;
						nCursor += 2;
						continue;
					}
					++nCursor;
					continue;
				}
				if (bInLineComment)
				{
					++nCursor;
					continue;
				}
				if (bInString)
				{
					if (cCharacter == '\\')
					{
						nCursor += 2;
						continue;
					}
					if (cCharacter == '"')
					{
						bInString = false;
					}
					++nCursor;
					continue;
				}

				if (cCharacter == '/' && cNextCharacter == '/') { bInLineComment = true; nCursor += 2; continue; }
				if (cCharacter == '/' && cNextCharacter == '*') { bInBlockComment = true; nCursor += 2; continue; }
				if (cCharacter == '"') { bInString = true; ++nCursor; continue; }
				++nCursor;
			}
		}

		// Resolves an include name to a file: beside the including file for a quoted
		// include, then in the directories the compiler was given, in order. The
		// result is absolute so a cycle is found whatever spelling a file uses.
		bool ResolveInclude(
			const std::string& sIncludeName,
			bool bIsQuoted,
			const std::string& sIncludingDirectory,
			const std::vector<std::string>& sIncludeDirectories,
			std::string& outResolvedPath)
		{
			outResolvedPath.clear();
			if (sIncludeName.empty())
			{
				return false;
			}

			if (bIsQuoted && !sIncludingDirectory.empty())
			{
				const std::string sCandidate = FilePathUtility::Combine(sIncludingDirectory, sIncludeName);
				if (FilePathUtility::DoesFileExist(sCandidate))
				{
					outResolvedPath = FilePathUtility::GetAbsolutePath(sCandidate);
					return true;
				}
			}

			for (const std::string& sIncludeDirectory : sIncludeDirectories)
			{
				const std::string sCandidate = FilePathUtility::Combine(sIncludeDirectory, sIncludeName);
				if (FilePathUtility::DoesFileExist(sCandidate))
				{
					outResolvedPath = FilePathUtility::GetAbsolutePath(sCandidate);
					return true;
				}
			}
			return false;
		}

		// Expands one source text, one include at a time. openFiles holds the
		// files the CURRENT chain is inside, which is what turns a self-include
		// into a reported cycle instead of a loop.
		HlslccResult ExpandSource(
			const std::string& sSourceText,
			const std::string& sSourceName,
			const std::string& sSourceDirectory,
			const std::vector<std::string>& sIncludeDirectories,
			uint32_t uDepth,
			std::vector<std::string>& openFiles,
			std::string& outExpandedText,
			std::string& outErrorText)
		{
			if (uDepth > IncludeResolver::k_nMaxIncludeDepth)
			{
				outErrorText = "the #include chain of '" + sSourceName + "' is deeper than " +
					std::to_string(IncludeResolver::k_nMaxIncludeDepth) + " file(s), so it is not expanded";
				std::fprintf(stderr, "error: %s\n", outErrorText.c_str());
				return HlslccResult::FailIncludeLimit;
			}

			outExpandedText.reserve(sSourceText.size());
			bool bInBlockComment = false;
			size_t nLineOffset = 0;

			while (nLineOffset < sSourceText.size())
			{
				size_t nLineEndOffset = sSourceText.find('\n', nLineOffset);
				const bool bHasNewline = (nLineEndOffset != std::string::npos);
				if (!bHasNewline)
				{
					nLineEndOffset = sSourceText.size();
				}
				const std::string sLine = sSourceText.substr(nLineOffset, nLineEndOffset - nLineOffset);
				nLineOffset = bHasNewline ? (nLineEndOffset + 1u) : sSourceText.size();

				// The directive is read only when the line is NOT already inside a
				// block comment; the state is then updated for the next line.
				const bool bWasInBlockComment = bInBlockComment;
				IncludeDirective directive;
				bool bIsIncludeDirective = false;
				if (!bWasInBlockComment)
				{
					size_t nCursor = 0;
					while (nCursor < sLine.size() && (sLine[nCursor] == ' ' || sLine[nCursor] == '\t'))
					{
						++nCursor;
					}
					if (nCursor < sLine.size() && sLine[nCursor] == '#')
					{
						bIsIncludeDirective = ParseIncludeDirective(sLine, directive);
					}
				}
				if (!bIsIncludeDirective)
				{
					UpdateBlockCommentState(sLine, bInBlockComment);

					outExpandedText += sLine;
					if (bHasNewline)
					{
						outExpandedText += '\n';
					}
					if (outExpandedText.size() > IncludeResolver::k_nMaxExpandedByteCount)
					{
						outErrorText = "'" + sSourceName + "' expands to more than " +
							std::to_string(IncludeResolver::k_nMaxExpandedByteCount) + " byte(s), so it is not expanded";
						std::fprintf(stderr, "error: %s\n", outErrorText.c_str());
						return HlslccResult::FailIncludeLimit;
					}
					continue;
				}

				std::string sResolvedPath;
				if (!ResolveInclude(directive.Name, directive.bIsQuoted, sSourceDirectory,
					sIncludeDirectories, sResolvedPath))
				{
					outErrorText = "'" + sSourceName + "' includes " +
						(directive.bIsQuoted ? "\"" : "<") + directive.Name +
						(directive.bIsQuoted ? "\"" : ">") +
						", which none of the include directories holds";
					std::fprintf(stderr, "error: %s\n", outErrorText.c_str());
					return HlslccResult::FailIncludeNotFound;
				}

				for (const std::string& sOpenFile : openFiles)
				{
					if (ArePathsEqual(sOpenFile, sResolvedPath))
					{
						outErrorText = "the #include chain of '" + sSourceName + "' is cyclic: '" +
							sResolvedPath + "' is already being included";
						std::fprintf(stderr, "error: %s\n", outErrorText.c_str());
						return HlslccResult::FailIncludeCycle;
					}
				}

				std::string sIncludedText;
				if (!ReadWholeFile(sResolvedPath, sIncludedText))
				{
					outErrorText = "cannot read the included file '" + sResolvedPath + "'";
					std::fprintf(stderr, "error: %s\n", outErrorText.c_str());
					return HlslccResult::FailIncludeNotFound;
				}

				std::string sIncludedExpandedText;
				openFiles.push_back(sResolvedPath);
				const HlslccResult eResult = ExpandSource(
					sIncludedText,
					sResolvedPath,
					FilePathUtility::GetDirectory(sResolvedPath),
					sIncludeDirectories,
					uDepth + 1u,
					openFiles,
					sIncludedExpandedText,
					outErrorText);
				openFiles.pop_back();

				if (eResult != HlslccResult::Success)
				{
					return eResult;
				}

				outExpandedText += sIncludedExpandedText;
				if (bHasNewline)
				{
					outExpandedText += '\n';
				}
				if (outExpandedText.size() > IncludeResolver::k_nMaxExpandedByteCount)
				{
					outErrorText = "'" + sSourceName + "' expands to more than " +
						std::to_string(IncludeResolver::k_nMaxExpandedByteCount) + " byte(s), so it is not expanded";
					std::fprintf(stderr, "error: %s\n", outErrorText.c_str());
					return HlslccResult::FailIncludeLimit;
				}
			}

			return HlslccResult::Success;
		}
	}

	HlslccResult IncludeResolver::Expand(
		const std::string& sSourceText,
		const std::string& sSourceName,
		const std::string& sSourceDirectory,
		const std::vector<std::string>& sIncludeDirectories,
		std::string& outExpandedText,
		std::string& outErrorText)
	{
		outErrorText.clear();
		outExpandedText.clear();

		std::vector<std::string> openFiles;
		const HlslccResult eResult = ExpandSource(
			sSourceText, sSourceName, sSourceDirectory, sIncludeDirectories, 0u, openFiles,
			outExpandedText, outErrorText);
		if (eResult != HlslccResult::Success)
		{
			outExpandedText.clear();
		}
		return eResult;
	}

	HlslccResult IncludeResolver::SourceDeclaresFunction(
		const std::string& sSourceText,
		const std::string& sSourceName,
		const std::string& sSourceDirectory,
		const std::vector<std::string>& sIncludeDirectories,
		const std::string& sFunctionName,
		bool& outDeclaresFunction,
		std::string& outErrorText)
	{
		outDeclaresFunction = false;

		std::string sExpandedText;
		const HlslccResult eResult = Expand(
			sSourceText, sSourceName, sSourceDirectory, sIncludeDirectories, sExpandedText, outErrorText);
		if (eResult != HlslccResult::Success)
		{
			return eResult;
		}

		outDeclaresFunction = DoesTextDeclareFunction(sExpandedText, sFunctionName);
		return HlslccResult::Success;
	}

	bool IncludeResolver::DoesTextDeclareFunction(const std::string& sSourceText, const std::string& sFunctionName)
	{
		if (sFunctionName.empty())
		{
			return false;
		}

		size_t nSearchOffset = 0;
		while (nSearchOffset < sSourceText.size())
		{
			const size_t nNameOffset = sSourceText.find(sFunctionName, nSearchOffset);
			if (nNameOffset == std::string::npos)
			{
				return false;
			}
			nSearchOffset = nNameOffset + sFunctionName.size();

			if (nNameOffset > 0 && IsIdentifierCharacter(sSourceText[nNameOffset - 1]))
			{
				continue;
			}
			if (nSearchOffset < sSourceText.size() && IsIdentifierCharacter(sSourceText[nSearchOffset]))
			{
				continue;
			}

			// The name has to be a DEFINITION or a declaration: an identifier
			// followed by '('. A call site reads the same way, which is why the
			// entry-point pragma is what makes this a decision the shader author
			// asked for.
			size_t nCursor = nSearchOffset;
			while (nCursor < sSourceText.size() && IsWhitespace(sSourceText[nCursor]))
			{
				++nCursor;
			}
			if (nCursor < sSourceText.size() && sSourceText[nCursor] == '(')
			{
				return true;
			}
		}
		return false;
	}
}
