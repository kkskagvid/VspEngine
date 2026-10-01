#include "ShaderSourceInjector.h"

#include <cstring>

#include "FilePathUtility.h"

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
			"// Injected by HLSLCC: the engine's attribute vocabulary.\n"
			"//\n"
			"// A shader says WHAT a declaration is; the ENGINE says WHERE it lives. Every\n"
			"// descriptor is numbered by the engine (VspCore/Graphics/ShaderBindings.h): the\n"
			"// camera block sits on binding 0 of set 0, the bindless texture array on 1 and\n"
			"// its sampler on 2 - so a shader never writes a vk::binding, a\n"
			"// vk::descriptor_set or a register(...) of its own.\n"
			"//\n"
			"//   VSP_LOCATION(Location)              a vertex input, or a value interpolated\n"
			"//                                       from the vertex to the fragment stage\n"
			"//   VSP_INDEX(Index)                    a render-target index\n"
			"//   VSP_BUILTIN(BuiltIn)                a Vulkan built-in\n"
			"//   VSP_INPUT_ATTACHMENT_INDEX(Index)   a subpass input attachment\n"
			"//   VSP_BINDING(Binding, Set)           an EXPLICIT binding. Naming one keeps\n"
			"//                                       the shader's own numbers and turns the\n"
			"//                                       engine's automatic numbering off for the\n"
			"//                                       whole Pass, so it is the exception a\n"
			"//                                       shader writes only when it means it.\n"
			"//\n"
			"// THE UNIFORM-BLOCK VOCABULARY. A block is opened with\n"
			"// VSP_CONSTANT_BUFFER(Name), closed with VSP_CONSTANT_BUFFER_END, and its\n"
			"// members are then read by their own names (the same shape as Unity's\n"
			"// CBUFFER_START(name) / CBUFFER_END):\n"
			"//\n"
			"//     VSP_CONSTANT_BUFFER(Camera)\n"
			"//         column_major float4x4 ViewProjectionMatrix;\n"
			"//         float4 CameraPosition;\n"
			"//     VSP_CONSTANT_BUFFER_END\n"
			"//\n"
			"//   Camera     the per-frame camera block: a UNIFORM BUFFER the engine fills\n"
			"//              and binds once per frame (binding 0 of set 0). It must be the\n"
			"//              FIRST uniform buffer a Pass declares - the engine numbers the\n"
			"//              blocks of a pass in declaration order, so the frame's camera\n"
			"//              comes first and everything else follows it.\n"
			"//   Object     the per-draw push-constant block of a 3D draw: its world matrix,\n"
			"//              its material values and its light.\n"
			"//   Material   the per-draw push-constant block of a material-driven draw.\n"
			"//   Ui         the per-draw push-constant block of an interface draw.\n"
			"//   Sky        the per-draw push-constant block of the sky.\n"
			"//\n"
			"// Every name but Camera is a PUSH-CONSTANT block, and a shader never writes\n"
			"// [[vk::push_constant]] itself: it states which of the engine's blocks it means\n"
			"// and the engine puts that block where it belongs - the uniform buffer the\n"
			"// engine binds, or the push-constant range the pipeline reserves.\n"
			"//\n"
			"// LAYOUT. A block is laid out by NATURAL ALIGNMENT: a float4 or a float4x4\n"
			"// member is 16-byte aligned and a block is a whole number of 16-byte rows, so a\n"
			"// member's offset is simply the sum of the sizes before it. There is therefore\n"
			"// no offset attribute in this vocabulary - group scalars into a float4 (or a\n"
			"// uint4) instead of packing them with explicit offsets, which is also what keeps\n"
			"// the block byte-identical to the managed struct the pipeline fills it with:\n"
			"// the engine compares the size the shader declares with the one it reflects.\n"
			"// ---------------------------------------------------------------------------\n"
			"#ifndef VSP_VULKAN_ATTRIBUTES_INJECTED\n"
			"#define VSP_VULKAN_ATTRIBUTES_INJECTED 1\n"
			"#define VSP_LOCATION(Location)               [[vk::location(Location)]]\n"
			"#define VSP_BINDING(Binding, Set)            [[vk::binding(Binding, Set)]]\n"
			"#define VSP_INDEX(Index)                     [[vk::index(Index)]]\n"
			"#define VSP_BUILTIN(BuiltIn)                 [[vk::builtin(BuiltIn)]]\n"
			"#define VSP_INPUT_ATTACHMENT_INDEX(Index)    [[vk::input_attachment_index(Index)]]\n"
			"#define VSP_CONSTANT_BUFFER(Name)            VSP_CONSTANT_BUFFER_BEGIN_##Name\n"
			"#define VSP_CONSTANT_BUFFER_END(Name)        VSP_CONSTANT_BUFFER_END_##Name\n"
			"\n"
			"// Camera: the per-frame UNIFORM BUFFER the engine binds once (binding 0 of set 0).\n"
			"// A cbuffer, so its members are read by their own names.\n"
			"#define VSP_CONSTANT_BUFFER_BEGIN_Camera     cbuffer VspCamera {\n"
			"#define VSP_CONSTANT_BUFFER_END_Camera       };\n"
			"\n"
			"// The PUSH-CONSTANT blocks. Vulkan's push_constant attribute applies to a global\n"
			"// VARIABLE of struct type, so each name declares its struct and the buffer the\n"
			"// shader reads it through - which is why a push-constant member is written\n"
			"// VspObject.WorldMatrix and not WorldMatrix: the block has a name.\n"
			"#define VSP_CONSTANT_BUFFER_BEGIN_Object     struct VspObjectConstants {\n"
			"#define VSP_CONSTANT_BUFFER_END_Object       }; [[vk::push_constant]] ConstantBuffer<VspObjectConstants> VspObject;\n"
			"#define VSP_CONSTANT_BUFFER_BEGIN_Material   struct VspMaterialConstants {\n"
			"#define VSP_CONSTANT_BUFFER_END_Material     }; [[vk::push_constant]] ConstantBuffer<VspMaterialConstants> VspMaterial;\n"
			"#define VSP_CONSTANT_BUFFER_BEGIN_Ui         struct VspUiConstants {\n"
			"#define VSP_CONSTANT_BUFFER_END_Ui           }; [[vk::push_constant]] ConstantBuffer<VspUiConstants> VspUi;\n"
			"#define VSP_CONSTANT_BUFFER_BEGIN_Sky        struct VspSkyConstants {\n"
			"#define VSP_CONSTANT_BUFFER_END_Sky          }; [[vk::push_constant]] ConstantBuffer<VspSkyConstants> VspSky;\n"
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
		// The spellings a shader can name a binding with: the vk:: attribute, the
		// DXC register annotation and the engine's own shorthand for it. A file
		// that uses the shorthand is caught by the shorthand, and a file that
		// defines it is caught by the attribute inside the definition.
		//
		// The scan runs on the source the shader AUTHOR wrote - before this
		// injector prepends its prologue - so the shorthand's own definition in
		// the injected text is never mistaken for a shader naming a binding.
		return sSourceText.find("vk::binding") != std::string::npos ||
			sSourceText.find("register(") != std::string::npos ||
			sSourceText.find("VSP_BINDING") != std::string::npos;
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

		// Every candidate is an "include root": the directory that carries
		// "vk/spirv.h" is "<root>/hlsl", which is what the compiler is given.
		std::vector<std::string> sIncludeRoots;

		const std::string sDxcRoot = FilePathUtility::GetEnvironmentValue("VSP_DXC_ROOT");
		if (!sDxcRoot.empty())
		{
			sIncludeRoots.push_back(FilePathUtility::Combine(sDxcRoot, "inc"));
		}
		const std::string sDxcRootAlternative = FilePathUtility::GetEnvironmentValue("DXC_ROOT");
		if (!sDxcRootAlternative.empty())
		{
			sIncludeRoots.push_back(FilePathUtility::Combine(sDxcRootAlternative, "inc"));
		}
		const std::string sVulkanSdkRoot = FilePathUtility::GetEnvironmentValue("VULKAN_SDK");
		if (!sVulkanSdkRoot.empty())
		{
			sIncludeRoots.push_back(FilePathUtility::Combine(sVulkanSdkRoot, "Include\\dxc"));
			sIncludeRoots.push_back(FilePathUtility::Combine(sVulkanSdkRoot, "Include"));
		}

		// The copy vendored in the repository, reached from the executable of
		// whichever module is asking (HLSLCC.exe or the engine).
		const std::string sExecutableDirectory = FilePathUtility::GetExecutableDirectory();
		if (!sExecutableDirectory.empty())
		{
			sIncludeRoots.push_back(FilePathUtility::Combine(sExecutableDirectory, "..\\..\\..\\Source\\Thirdparty\\dxc\\inc"));
			sIncludeRoots.push_back(FilePathUtility::Combine(sExecutableDirectory, "..\\Thirdparty\\dxc\\inc"));
		}
		sIncludeRoots.push_back("Engine\\Source\\Thirdparty\\dxc\\inc");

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
