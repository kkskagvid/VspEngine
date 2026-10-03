#pragma once

#include <cstdint>
#include <string>
#include <vector>

#include "Result.h"

namespace Hlslcc
{
	// -------------------------------------------------------------------------
	// IncludeResolver
	// -------------------------------------------------------------------------
	// Expands the #include directives of a source text RECURSIVELY, so a question
	// about the source - "does it declare this entry point?" - can be answered
	// about the WHOLE source instead of only the text a Pass block happens to
	// hold. A Pass may define PassVertex / PassFragment in a file it includes, and
	// that is exactly what this resolves.
	//
	// The search directories are the ones the HLSL compiler is given: the shader's
	// own directory, --builtin-directory and the -I directories (plus the Vulkan
	// namespace directory when the prologue is injected). A QUOTED include is
	// first looked for beside the file that writes it, then in that list; an
	// angle include only in the list - which is what a compiler does.
	//
	// The resolver's responsibility is TEXT EXPANSION AND CYCLE DETECTION and
	// nothing else: it does not evaluate the preprocessor (no #if, no macros) and
	// never talks to the compiler. What it produces is only used to DECIDE
	// something - Compiler::CompilePass still hands DXC the source it always did,
	// so line numbers and diagnostics stay the compiler's own.
	//
	// A missing include, an include cycle, or a source that grows past the limits
	// below is a HlslccResult and a message, printed where it is detected. Nothing
	// throws.
	// -------------------------------------------------------------------------
	class IncludeResolver
	{
	public:
		// Longest #include chain a source may have. A deeper one is REPORTED
		// rather than followed: the expansion is the tool's, and a runaway chain
		// must not become a hang.
		static constexpr uint32_t k_nMaxIncludeDepth = 32;

		// Largest expanded text the resolver produces, in bytes. A real shader is a
		// few hundred kilobytes at most; more than this is a mistake (or an
		// attack) and is reported.
		static constexpr uint32_t k_nMaxExpandedByteCount = 16u * 1024u * 1024u;

		// Expands every #include of sSourceText, recursively. sSourceName is what
		// the messages call the text; sSourceDirectory is the directory a quoted
		// include of the text is first looked in ("." or empty is fine).
		static HlslccResult Expand(
			const std::string& sSourceText,
			const std::string& sSourceName,
			const std::string& sSourceDirectory,
			const std::vector<std::string>& sIncludeDirectories,
			std::string& outExpandedText,
			std::string& outErrorText);

		// Expands the source and answers whether the whole of it declares a
		// function with this name. A failure means the source could not be
		// expanded - not that the function is absent, which is what
		// outDeclaresFunction says.
		static HlslccResult SourceDeclaresFunction(
			const std::string& sSourceText,
			const std::string& sSourceName,
			const std::string& sSourceDirectory,
			const std::vector<std::string>& sIncludeDirectories,
			const std::string& sFunctionName,
			bool& outDeclaresFunction,
			std::string& outErrorText);

		// The plain text scan the expanded text is asked: true when the text
		// declares a function with this name (an identifier followed by "(", not
		// part of a longer word). It is a scan, not a parse - which is what the
		// entry-point pragma needs, and what ShaderFile::SourceDeclaresFunction
		// has always done.
		static bool DoesTextDeclareFunction(const std::string& sSourceText, const std::string& sFunctionName);
	};
}
