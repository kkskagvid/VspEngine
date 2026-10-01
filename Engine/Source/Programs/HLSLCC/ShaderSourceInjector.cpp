#include "ShaderSourceInjector.h"

#include <cstring>

#include "FilePathUtility.h"
#include "PathConfiguration.h"

namespace Hlslcc
{
	namespace
	{
		// Prologue injected in front of every shader. It is guarded, so a shader
		// that already carries it (or that opts out) is never affected twice.
		const char* const k_sVulkanNamespacePrologue =
			"// ---------------------------------------------------------------------------\n"
			"// Injected by HLSLCC: the Vulkan HLSL namespace.\n"
			"// ---------------------------------------------------------------------------\n"
			"#ifndef VSP_VULKAN_NAMESPACE_INJECTED\n"
			"#define VSP_VULKAN_NAMESPACE_INJECTED 1\n"
			"#include <vk/spirv.h>\n"
			"#endif\n";

		const char* const k_sEngineAttributePrologue =
			"// ---------------------------------------------------------------------------\n"
			"// Injected by HLSLCC: the engine's uniform-block vocabulary.\n"
			"//\n"
			"// A shader says WHAT it reads; the ENGINE says WHERE that lives. Every\n"
			"// descriptor is numbered by the engine (VspCore/Graphics/ShaderBindings.h):\n"
			"// the camera block sits on binding 0 of set 0, the per-draw block on binding 1,\n"
			"// the bindless texture array on 2 and its sampler on 3 - so a shader never\n"
			"// writes a vk::binding, a vk::descriptor_set or a register(...) of its own,\n"
			"// and it never declares a push constant.\n"
			"//\n"
			"// INTERFACE ATTRIBUTES COME FROM HLSL SEMANTICS. A vertex input, a value\n"
			"// interpolated to the fragment stage and a render target are declared with\n"
			"// their semantic (POSITION, NORMAL, COLOR, TEXCOORD0, SV_Target0, ...), and\n"
			"// the compiler derives the location from it. There is deliberately no\n"
			"// VSP_LOCATION-style shorthand: the semantic IS the interface.\n"
			"//\n"
			"// THE UNIFORM-BLOCK VOCABULARY. A block is opened with\n"
			"// VSP_CONSTANT_BUFFER(Name), closed with VSP_CONSTANT_BUFFER_END(Name), and its\n"
			"// members are read by their OWN names (the same shape as Unity's\n"
			"// CBUFFER_START(name) / CBUFFER_END):\n"
			"//\n"
			"//     VSP_CONSTANT_BUFFER(Camera)\n"
			"//         column_major float4x4 ViewProjectionMatrix;\n"
			"//         float4 CameraPosition;\n"
			"//     VSP_CONSTANT_BUFFER_END(Camera)\n"
			"//\n"
			"//   Camera     the per-frame camera block: a uniform buffer the engine fills and\n"
			"//              binds once per frame. It is the block whose name marks it as the\n"
			"//              frame's - VSP_CONSTANT_BUFFER(Camera) is what puts it on binding 0.\n"
			"//   the rest   the per-draw block of one draw (Object, Material, Ui, Sky, ...):\n"
			"//              the pipeline fills it and the engine binds it at binding 1. A Pass\n"
			"//              may declare ONE of them; a name the engine does not know is a\n"
			"//              per-draw block like any other, so a shader may call its own block\n"
			"//              whatever it means.\n"
			"//\n"
			"// Every block is a cbuffer - there are no push constants anywhere in the engine -\n"
			"// and a shader never writes [[vk::binding]] for one: which block it is decides\n"
			"// the binding, and HLSLCC writes that number into the compiled SPIR-V.\n"
			"//\n"
			"// LAYOUT. A block is laid out by NATURAL ALIGNMENT: a float4 or a float4x4\n"
			"// member is 16-byte aligned and a block is a whole number of 16-byte rows, so a\n"
			"// member's offset is simply the sum of the sizes before it. There is therefore\n"
			"// no offset attribute in this vocabulary - group scalars into a float4 (or a\n"
			"// uint4) instead of packing them with explicit offsets, which is also what keeps\n"
			"// the block byte-identical to the managed struct the pipeline fills it with. A\n"
			"// block has to fit the range the engine binds one with (256 bytes: what every\n"
			"// device guarantees), which it checks while loading the shader.\n"
			"// ---------------------------------------------------------------------------\n"
			"#ifndef VSP_VULKAN_ATTRIBUTES_INJECTED\n"
			"#define VSP_VULKAN_ATTRIBUTES_INJECTED 1\n"
			"#define VSP_CONSTANT_BUFFER(Name)            VSP_CONSTANT_BUFFER_BEGIN_##Name\n"
			"#define VSP_CONSTANT_BUFFER_END(Name)        VSP_CONSTANT_BUFFER_END_##Name\n"
			"\n"
			"// Every block is a cbuffer with NO instance name, so its members are read by\n"
			"// their own names. The camera block is spelled VspCamera because that name is\n"
			"// what marks it for the engine's binding rule; every other name becomes a\n"
			"// per-draw block on the engine's per-draw binding.\n"
			"#define VSP_CONSTANT_BUFFER_BEGIN_Camera     cbuffer VspCamera {\n"
			"#define VSP_CONSTANT_BUFFER_END_Camera       };\n"
			"#define VSP_CONSTANT_BUFFER_BEGIN_Object     cbuffer VspObject {\n"
			"#define VSP_CONSTANT_BUFFER_END_Object       };\n"
			"#define VSP_CONSTANT_BUFFER_BEGIN_Material   cbuffer VspMaterial {\n"
			"#define VSP_CONSTANT_BUFFER_END_Material     };\n"
			"#define VSP_CONSTANT_BUFFER_BEGIN_Ui         cbuffer VspUi {\n"
			"#define VSP_CONSTANT_BUFFER_END_Ui           };\n"
			"#define VSP_CONSTANT_BUFFER_BEGIN_Sky        cbuffer VspSky {\n"
			"#define VSP_CONSTANT_BUFFER_END_Sky          };\n"
			"#endif\n";

		// Counts the lines a text block consists of (used to map diagnostics).
		uint32_t CountLines(const std::string& sText)
		{
			uint32_t uLineCount = 0;
			for (char cCharacter : sText)
			{
				if (cCharacter == '\n')
				{
					++uLineCount;
				}
			}
			return uLineCount;
		}
	}

	bool ShaderSourceInjector::IsInjectionDisabled(const std::string& sSourceText)
	{
		return sSourceText.find(k_sVulkanNamespaceOptOutMacro) != std::string::npos ||
			sSourceText.find(k_sVulkanNamespaceGuardMacro) != std::string::npos;
	}

	bool ShaderSourceInjector::SourceTextSpecifiesBindings(const std::string& sSourceText)
	{
		// The spellings a shader can name a binding with: the vk:: attribute and
		// the DXC register annotation. A shader that writes one of them keeps its
		// own numbers instead of the engine's.
		//
		// The scan runs on the source the shader AUTHOR wrote - before this
		// injector prepends its prologue - so the vocabulary's own definition is
		// never mistaken for a shader naming a binding.
		return sSourceText.find("vk::binding") != std::string::npos ||
			sSourceText.find("register(") != std::string::npos;
	}

	size_t ShaderSourceInjector::FindPrologueInsertOffset(const std::string& sSourceText)
	{
		// Walk the leading run of blank lines, line comments, block comments and
		// preprocessor directives; the prologue goes right after it. That keeps
		// the shader's own leading #defines (including the opt-out macro) ahead
		// of the injected block.
		size_t nOffset = 0;
		bool bInBlockComment = false;

		while (nOffset < sSourceText.size())
		{
			const size_t nLineEndOffset = sSourceText.find('\n', nOffset);
			const size_t nNextOffset = (nLineEndOffset == std::string::npos) ? sSourceText.size() : nLineEndOffset + 1;
			const std::string sLine = sSourceText.substr(nOffset, nNextOffset - nOffset);

			size_t nCursor = 0;
			while (nCursor < sLine.size() && (sLine[nCursor] == ' ' || sLine[nCursor] == '\t' || sLine[nCursor] == '\r'))
			{
				++nCursor;
			}

			if (bInBlockComment)
			{
				const size_t nCommentEnd = sLine.find("*/", nCursor);
				if (nCommentEnd == std::string::npos)
				{
					nOffset = nNextOffset;
					continue;
				}
				bInBlockComment = false;
				nCursor = nCommentEnd + 2;
				while (nCursor < sLine.size() && (sLine[nCursor] == ' ' || sLine[nCursor] == '\t' || sLine[nCursor] == '\r'))
				{
					++nCursor;
				}
			}

			if (nCursor >= sLine.size() || sLine[nCursor] == '\n' || sLine[nCursor] == '\r')
			{
				nOffset = nNextOffset;   // Blank line.
				continue;
			}

			if (sLine.compare(nCursor, 2, "//") == 0)
			{
				nOffset = nNextOffset;   // Line comment.
				continue;
			}

			if (sLine.compare(nCursor, 2, "/*") == 0)
			{
				bInBlockComment = true;
				nOffset = nNextOffset;
				continue;
			}

			if (sLine[nCursor] == '#')
			{
				// The prologue has to land in front of the shader's first
				// #include, otherwise the included file would not see the macros
				// and the Vulkan namespace. Plain #defines stay ahead of it, so a
				// shader can still opt out with a leading define.
				if (sLine.compare(nCursor, 8, "#include") == 0)
				{
					break;
				}

				nOffset = nNextOffset;   // Preprocessor directive.
				continue;
			}

			break;   // First real declaration: the prologue belongs here.
		}

		return nOffset;
	}

	bool ShaderSourceInjector::FindVulkanNamespaceIncludeDirectory(std::string& outIncludeDirectory)
	{
		outIncludeDirectory.clear();

		const PathConfiguration& configuration = PathConfiguration::Get();

		// Every candidate is an "include root": the directory that carries
		// "vk/spirv.h" is "<root>/hlsl", which is what the compiler is given.
		std::vector<std::string> sIncludeRoots;

		// 1. A DXC installation an environment variable points at. Which variables
		//    those are and which member of each holds the headers is configuration.
		for (const std::string& sVariableName : configuration.GetDxcRootEnvironmentVariables())
		{
			const std::string sDxcRoot = FilePathUtility::GetEnvironmentValue(sVariableName.c_str());
			if (sDxcRoot.empty())
			{
				continue;
			}
			for (const std::string& sSubdirectory : configuration.GetDxcIncludeSubdirectories())
			{
				sIncludeRoots.push_back(FilePathUtility::Combine(sDxcRoot, sSubdirectory));
			}
		}

		// 2. The Vulkan SDK ships the same headers.
		for (const std::string& sVariableName : configuration.GetVulkanSdkEnvironmentVariables())
		{
			const std::string sVulkanSdkRoot = FilePathUtility::GetEnvironmentValue(sVariableName.c_str());
			if (sVulkanSdkRoot.empty())
			{
				continue;
			}
			for (const std::string& sSubdirectory : configuration.GetVulkanSdkIncludeSubdirectories())
			{
				sIncludeRoots.push_back(FilePathUtility::Combine(sVulkanSdkRoot, sSubdirectory));
			}
		}

		// 3. The roots the configuration names: the copy vendored in the
		//    repository among them, already resolved against the executable
		//    directory of whichever module is asking (HLSLCC.exe or the engine).
		for (const std::string& sConfiguredRoot : configuration.GetDxcIncludeRoots())
		{
			sIncludeRoots.push_back(sConfiguredRoot);
		}

		for (const std::string& sIncludeRoot : sIncludeRoots)
		{
			const std::string sVulkanNamespaceDirectory = FilePathUtility::Combine(sIncludeRoot, "hlsl");
			if (FilePathUtility::DoesFileExist(
				FilePathUtility::Combine(sVulkanNamespaceDirectory, k_sVulkanNamespaceHeader)))
			{
				outIncludeDirectory = sVulkanNamespaceDirectory;
				return true;
			}
		}

		// Every root was probed and none carried the header: saying WHAT was
		// probed is what turns "the namespace is missing" into something a person
		// can act on, because the usual cause is a path configuration that names
		// roots this machine does not have.
		for (const std::string& sIncludeRoot : sIncludeRoots)
		{
			std::fprintf(stderr, "  probed include root: %s\n", sIncludeRoot.c_str());
		}
		return false;
	}

	HlslccResult ShaderSourceInjector::Inject(
		const std::string& sSourceText,
		const InjectionOptions& options,
		InjectionResult& outResult,
		std::string& outErrorText)
	{
		outErrorText.clear();
		outResult = InjectionResult();

		if (!options.bInjectVulkanNamespace && !options.bInjectEngineAttributeShorthands)
		{
			outResult.SourceText = sSourceText;
			return HlslccResult::Success;
		}

		if (IsInjectionDisabled(sSourceText))
		{
			// The shader carries its own copy (or asked to be left alone).
			outResult.SourceText = sSourceText;
			return HlslccResult::Success;
		}

		std::string sPrologue;
		if (options.bInjectVulkanNamespace)
		{
			std::string sIncludeDirectory;
			if (FindVulkanNamespaceIncludeDirectory(sIncludeDirectory))
			{
				sPrologue += k_sVulkanNamespacePrologue;
				outResult.bVulkanNamespaceHeaderIncluded = true;
				outResult.VulkanNamespaceIncludeDirectory = sIncludeDirectory;
			}
			else
			{
				// Without "<root>/hlsl/vk/spirv.h" the Vulkan namespace cannot be
				// injected at all. Saying so HERE is what keeps the failure from
				// surfacing later as a confusing "vk is not defined" from DXC - and
				// it names the file that was looked for.
				std::fprintf(stderr,
					"warning: '%s' could not be found under any include root (VSP_DXC_ROOT, DXC_ROOT, "
					"VULKAN_SDK, the executable's own Thirdparty/dxc); the Vulkan namespace is NOT "
					"injected into this source\n",
					k_sVulkanNamespaceHeader);
			}
		}

		if (options.bInjectEngineAttributeShorthands)
		{
			sPrologue += k_sEngineAttributePrologue;
			outResult.bEngineAttributeShorthandsIncluded = true;
		}

		if (sPrologue.empty())
		{
			outResult.SourceText = sSourceText;
			return HlslccResult::Success;
		}

		const size_t nInsertOffset = FindPrologueInsertOffset(sSourceText);
		outResult.SourceText.reserve(sSourceText.size() + sPrologue.size());
		outResult.SourceText.append(sSourceText, 0, nInsertOffset);
		outResult.SourceText += sPrologue;
		outResult.SourceText.append(sSourceText, nInsertOffset, std::string::npos);
		outResult.uInjectedLineCount = CountLines(sPrologue);
		return HlslccResult::Success;
	}
}
