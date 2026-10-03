#pragma once

#include <string>
#include <vector>

#include "Result.h"
#include "ShaderDefinition.h"
#include "ShaderReflection.h"

namespace Hlslcc
{
	// -------------------------------------------------------------------------
	// ShaderFile (.vsf)
	// -------------------------------------------------------------------------
	// A .vsf shader file is the engine's shader asset. It carries everything a
	// shader needs in ONE file:
	//
	//   Properties                  the values the editor shows
	//   {
	//       _Tint ("Tint", Color) = (1, 1, 1, 1)
	//       _ColorMode ("Color Mode", Float) = 3
	//   }
	//
	//   Shader "Vsp/Triangle2D"     the shader: its settings and its passes
	//   {
	//       Queue = "Geometry"
	//       Variant _TINT_ENABLED
	//
	//       Pass                    the shader code; HLSL, with #include allowed
	//       {                       and the entry points named by pragma
	//           LightMode = "Forward"
	//           #pragma vertex PassVertex
	//           #pragma fragment PassFragment
	//           #pragma multi_variant_local _FLAT_COLOR
	//           #include "Triangle2DCommon.hlsl"
	//           ... HLSL ...
	//       }
	//
	//       Pass "Second"           a Shader block may hold SEVERAL Pass blocks;
	//       {                       each one is compiled on its own, against the
	//           ...                 shader's variants
	//       }
	//   }
	//
	// The Pass blocks live INSIDE the Shader block. The four variant pragmas are:
	//   #pragma variant             ...  strippable, global keyword
	//   #pragma variant_local       ...  strippable, local keyword
	//   #pragma multi_variant       ...  always kept, global keyword
	//   #pragma multi_variant_local ...  always kept, local keyword
	// (see ShaderDefinition.h for what "strippable" means). They may be written in
	// a Pass block or in the Shader block itself.
	//
	// A Pass also declares WHAT IT IS FOR with "LightMode = ...", one of:
	//   Forward        lit geometry drawn into the frame's colour target (DEFAULT)
	//   ShadowCaster   a caster's depth, rendered from the LIGHT
	//   DepthOnly      depth only, rendered from the camera
	//   Unlit          geometry with no lighting at all
	// The mode is carried into the compiled pass, the manifest and the shader
	// container's metadata, so the engine can pick the pass a shadow pass, a depth
	// pre-pass or the visible lit geometry needs without a second file. An unknown
	// mode is a REFUSED shader whose message names the accepted ones. The setting
	// is parsed case-insensitively, and a Pass that declares none is Forward.
	//
	// A file WITHOUT a Shader block is treated as plain HLSL: the whole text
	// becomes one pass, which keeps the engine's runtime compiler working for
	// shader source it is handed directly.
	// -------------------------------------------------------------------------

	// One Pass block of a shader file.
	struct ShaderPass
	{
		char Name[k_nMaxShaderKeywordLength] = {};
		std::string SourceText;                  // HLSL with the shader pragmas removed.
		std::string VertexEntryPoint;            // "#pragma vertex" value or the default.
		std::string FragmentEntryPoint;          // "#pragma fragment" value or the default.

		// "LightMode = ..." of the Pass block, or Forward when it declares none.
		ShaderLightMode eLightMode = k_eDefaultLightMode;
	};

	class ShaderFile
	{
	public:
		static constexpr const char* k_sDefaultVertexEntryPoint = "PassVertex";
		static constexpr const char* k_sDefaultFragmentEntryPoint = "PassFragment";

		// Reads a .vsf file from disk and parses it. Returns FailCannotOpenFile
		// when it cannot be read.
		HlslccResult LoadFromFile(const std::string& sFilePath, std::string& outErrorText);

		// Parses source text that is already in memory. Plain HLSL without a
		// Shader block is accepted and becomes a single pass.
		HlslccResult LoadFromSource(
			const std::string& sSourceText,
			const std::string& sDisplayName,
			std::string& outErrorText);

		const std::string& GetSourceText() const { return m_sSourceText; }
		const std::string& GetDisplayName() const { return m_sDisplayName; }
		const std::string& GetFilePath() const { return m_sFilePath; }

		// "Shader \"Name\"" of the file; falls back to the display name.
		const std::string& GetShaderName() const { return m_sShaderName; }
		void SetShaderName(const std::string& sShaderName) { m_sShaderName = sShaderName; }

		// Render queue the shader belongs to (default: Geometry).
		uint32_t GetRenderQueue() const { return m_uRenderQueue; }
		void SetRenderQueue(uint32_t uRenderQueue) { m_uRenderQueue = uRenderQueue; }

		const std::vector<ShaderProperty>& GetProperties() const { return m_Properties; }
		const std::vector<ShaderKeywordGroup>& GetKeywordGroups() const { return m_KeywordGroups; }

		uint32_t GetPassCount() const { return static_cast<uint32_t>(m_Passes.size()); }
		const ShaderPass& GetPass(uint32_t uPassIndex) const { return m_Passes[uPassIndex]; }

		// Directory the file lives in: the base for its #include directives.
		std::string GetSourceDirectory() const;

		// True when the pass declares a function with this name.
		static bool SourceDeclaresFunction(const std::string& sSourceText, const std::string& sFunctionName);

		// Parses a "#pragma <name>" line out of a pass body. Returns false when the
		// line is not that pragma.
		static bool ParsePragmaLine(const std::string& sLine, const std::string& sPragmaName, std::vector<std::string>& outArguments);

		// Adds or replaces a keyword group declared by the command line.
		void AddOrReplaceKeywordGroup(const ShaderKeywordGroup& keywordGroup);

		// Overrides the entry point of every pass (used by the command line).
		void SetEntryPoint(ShaderStage eStage, const std::string& sEntryPointName);

		// True when any pass declares the entry point of the given stage. A pass may
		// declare it in the Pass block OR in a file the Pass block includes, so the
		// check follows #include against the same directories the compiler is given
		// (see IncludeResolver). Fails only when an include cannot be resolved, is
		// cyclic, or exceeds the expansion limits - which is a shader error, not an
		// answer of "no".
		HlslccResult HasEntryPoint(
			ShaderStage eStage,
			const std::vector<std::string>& sIncludeDirectories,
			bool& outHasEntryPoint,
			std::string& outErrorText) const;

	private:
		// Scans the whole file: the top-level blocks and, inside the Shader block,
		// the settings and every Pass block.
		void ParseBlocks();

		// Parses one "Properties { ... }" body.
		void ParsePropertiesBlock(const std::string& sBody);

		// Parses one "Shader { ... }" body: its settings lines and its Pass blocks.
		void ParseShaderBlock(const std::string& sMaskedSourceText, size_t nBodyOffset, size_t nBodyEndOffset);

		// Parses the "Queue = ..., Variant ..., ..." lines of a Shader block.
		void ParseShaderSettingLines(const std::string& sText);

		// Parses one "Pass { ... }" body.
		void ParsePassBlock(const std::string& sPassName, const std::string& sBody);

		// True when the file contains a block-opening keyword somewhere.
		bool FindBlockKeywordInFile(const char* pKeyword) const;

		// Message of the first semantic error a block parse found (an unknown
		// LightMode, say). LoadFromSource reports it right after the scan, so an
		// error is refused where it is detected instead of surfacing as HLSL that
		// will not compile.
		std::string m_sParseErrorText;

		std::string m_sSourceText;
		std::string m_sDisplayName;
		std::string m_sFilePath;

		std::string m_sShaderName;
		bool m_bHasShaderBlock = false;
		uint32_t m_uRenderQueue = 2000;   // Geometry.
		std::vector<ShaderProperty> m_Properties;
		std::vector<ShaderKeywordGroup> m_KeywordGroups;
		std::vector<ShaderPass> m_Passes;
	};
}
