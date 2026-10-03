#pragma once

#include <string>

#include "Result.h"

namespace Hlslcc
{
	// -------------------------------------------------------------------------
	// ShaderSourceInjector
	// -------------------------------------------------------------------------
	// Prepares shader source for the HLSL compiler by injecting the prologue the
	// engine relies on, so a shader file only contains the shader itself:
	//
	//   1. the VULKAN HLSL NAMESPACE - "#include <vk/spirv.h>" (plus the include
	//      directory that holds it) makes DXC's vk:: namespace available without
	//      the shader knowing where the compiler keeps its headers;
	//   2. the engine's UNIFORM-BLOCK RULES - the comment that says a shader never
	//      names a binding and never declares a push constant. The VOCABULARY a
	//      block is opened with (CONSTANT_BUFFER / CONSTANT_BUFFER_END) is NOT
	//      injected: it belongs to the builtin library
	//      (<Vsp/ConstantBuffer.hlsl>), so a shader's own source says what a block
	//      is. There is no attribute shorthand either: an interface variable is
	//      declared with its HLSL semantic (POSITION, TEXCOORD0, SV_Target0, ...)
	//      and the compiler derives the location.
	//
	// The prologue is inserted after the file's leading preprocessor block, so a
	// shader can still opt out with a leading
	//     #define VSP_NO_VULKAN_NAMESPACE
	// or by declaring VSP_VULKAN_NAMESPACE_INJECTED itself. Injection is
	// idempotent: a file that already carries the include is left alone.
	// -------------------------------------------------------------------------

	// Guard macro the injected prologue defines and tests.
	static constexpr const char* k_sVulkanNamespaceGuardMacro = "VSP_VULKAN_NAMESPACE_INJECTED";

	// Macro a shader defines to switch the injection off.
	static constexpr const char* k_sVulkanNamespaceOptOutMacro = "VSP_NO_VULKAN_NAMESPACE";

	// Header providing DXC's vk:: namespace, relative to the HLSL include root.
	static constexpr const char* k_sVulkanNamespaceHeader = "vk/spirv.h";

	// Name of the cbuffer CONSTANT_BUFFER(PerCamera) opens: the frame's camera
	// block, the one the engine binds from the frame rather than from the draw.
	// The name is what marks it - the binding rule is applied by NAME, so this
	// constant and the fixed-block table in SpirvBindingAssigner.cpp are the same
	// contract (see VspCore/Graphics/ShaderBindings.h for the whole list).
	static constexpr const char* k_sCameraBlockName = "VspPerCamera";

	struct InjectionOptions
	{
		// Inject the Vulkan HLSL namespace (available even when the header is
		// missing: only the #include is skipped then).
		bool bInjectVulkanNamespace = true;

		// Inject the engine's uniform-block RULES (the vocabulary itself lives in
		// the builtin library, so there is nothing else left to inject).
		bool bInjectEngineAttributeShorthands = true;
	};

	struct InjectionResult
	{
		// Source text handed to the compiler.
		std::string SourceText;

		// Number of lines prepended (the compiler reports line numbers relative
		// to this text, so diagnostics can be mapped back).
		uint32_t uInjectedLineCount = 0;

		bool bVulkanNamespaceHeaderIncluded = false;
		bool bEngineAttributeShorthandsIncluded = false;

		// Include directory that must be handed to the compiler so the injected
		// #include resolves; empty when no include was injected.
		std::string VulkanNamespaceIncludeDirectory;
	};

	class ShaderSourceInjector
	{
	public:
		// Injects the requested prologue into sSourceText.
		static HlslccResult Inject(
			const std::string& sSourceText,
			const InjectionOptions& options,
			InjectionResult& outResult,
			std::string& outErrorText);

		// Looks for "<dxcRoot>/inc/hlsl/vk/spirv.h". Returns false when the
		// compiler installation has no Vulkan namespace header; outIncludeDirectory
		// then stays empty.
		//
		// bReportProbedRoots controls the "probed include root" lines a FAILED
		// lookup prints: a caller that only wants the directory (the entry-point
		// check, which is not the place a missing namespace is reported) passes
		// false and asks quietly.
		static bool FindVulkanNamespaceIncludeDirectory(
			std::string& outIncludeDirectory,
			bool bReportProbedRoots = true);

		// True when the source text already asks for the injection to be skipped.
		static bool IsInjectionDisabled(const std::string& sSourceText);

		// True when the text names a descriptor binding itself - through
		// [[vk::binding]] or a register(...) annotation. Such a shader keeps its
		// own bindings; every other shader is numbered by the engine (see
		// SpirvBindingAssigner).
		//
		// The text scanned is the shader's OWN source, before the prologue is
		// injected, so nothing the injector writes is read as a use of it.
		static bool SourceTextSpecifiesBindings(const std::string& sSourceText);

	private:
		// Byte offset the prologue is inserted at: past the leading run of blank
		// lines, comments, preprocessor directives and whitespace.
		static size_t FindPrologueInsertOffset(const std::string& sSourceText);
	};
}
