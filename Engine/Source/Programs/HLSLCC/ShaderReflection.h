#pragma once

#include <cstdint>

namespace Hlslcc
{
	// -------------------------------------------------------------------------
	// Shader reflection
	// -------------------------------------------------------------------------
	// Description of what a compiled shader stage expects from the pipeline: its
	// interface variables, the descriptor bindings it reads and the layout of
	// its push-constant block. Everything is fixed-size plain data so reflection
	// never allocates and can be handed across the engine boundary unchanged.
	// -------------------------------------------------------------------------

	// Pipeline stage a compiled entry point belongs to.
	enum class ShaderStage : int32_t
	{
		Vertex = 0,
		Fragment = 1,
	};

	static constexpr uint32_t k_nShaderStageCount = 2;

	// Shader model profile the stage compiles against.
	const char* ToProfileName(ShaderStage eStage);

	// Short lower-case name used in file names and logs ("vertex"/"fragment").
	const char* ToStageName(ShaderStage eStage);

	// File-name extension HLSLCC writes for the stage ("vert"/"frag").
	const char* ToStageFileExtension(ShaderStage eStage);

	// What a reflected value is made of.
	enum class ShaderVariableClass : int32_t
	{
		Scalar = 0,
		Vector = 1,
		Matrix = 2,
		Struct = 3,
		Image = 4,
		Sampler = 5,
		Unknown = 6,
	};

	// The descriptor type a resource binding maps onto in Vulkan.
	enum class ShaderResourceKind : int32_t
	{
		Unknown = 0,
		UniformBuffer = 1,
		StorageBuffer = 2,
		SampledImage = 3,
		StorageImage = 4,
		Sampler = 5,
		CombinedImageSampler = 6,
	};

	const char* ToResourceKindName(ShaderResourceKind eKind);

	// Type of one reflected value.
	struct ShaderTypeInfo
	{
		ShaderVariableClass eClass = ShaderVariableClass::Unknown;
		uint32_t uComponentCount = 0;   // Scalars in a vector, columns in a matrix.
		uint32_t uRowCount = 0;         // Rows of a matrix (0 for non-matrices).
		uint32_t uByteSize = 0;         // Size of one element in bytes.
	};

	// One interface variable (shader input or output).
	static constexpr uint32_t k_nMaxShaderVariableNameLength = 128;
	static constexpr uint32_t k_nMaxShaderInputCount = 32;
	static constexpr uint32_t k_nMaxShaderOutputCount = 32;
	static constexpr uint32_t k_nMaxShaderResourceCount = 32;
	static constexpr uint32_t k_nMaxShaderConstantBufferCount = 8;
	static constexpr uint32_t k_nMaxShaderConstantBufferMemberCount = 32;

	struct ShaderVariable
	{
		char Name[k_nMaxShaderVariableNameLength] = {};
		uint32_t uLocation = 0;
		uint32_t uRegisterIndex = 0;   // Descriptor set (TReg/SReg space) for resources.
		uint32_t uBindingIndex = 0;    // Binding inside that set.
		bool bIsBuiltIn = false;       // True for SV_Position and friends.
		ShaderTypeInfo Type;
	};

	// One descriptor binding the stage reads.
	struct ShaderResourceBinding
	{
		char Name[k_nMaxShaderVariableNameLength] = {};
		ShaderResourceKind eKind = ShaderResourceKind::Unknown;
		uint32_t uDescriptorSet = 0;
		uint32_t uBinding = 0;
		uint32_t uDescriptorCount = 1;   // > 1 for arrays; 0 for an unsized runtime array.
		uint32_t uElementByteSize = 0;
	};

	// One member of a uniform block.
	struct ShaderConstantBufferMember
	{
		char Name[k_nMaxShaderVariableNameLength] = {};
		uint32_t uByteOffset = 0;
		uint32_t uByteSize = 0;
	};

	// -------------------------------------------------------------------------
	// One uniform block the stage declares
	// -------------------------------------------------------------------------
	// The engine has no push constants: every block a shader declares is a
	// uniform buffer, and the engine decides which binding it lives at (see
	// VspCore/Graphics/ShaderBindings.h). The engine numbers them the way the
	// vocabulary reads:
	//
	//   a name the engine FIXES (CONSTANT_BUFFER(PerCamera) and the five beside
	//   it)                          that name's own binding, 0 to 7
	//   a block of the pass's OWN    the next free slot of the binding slot pool,
	//   (any other name)             bindings 8 to 1023, in declaration order
	//
	// so a Pass declares at most one block per fixed name, and as many of its own
	// as the pool has slots. The block's members are kept
	// in the stage's flat ConstantBufferMembers array, the first uMemberCount of
	// them belonging to this block, in declaration order.
	// -------------------------------------------------------------------------
	struct ShaderConstantBuffer
	{
		char Name[k_nMaxShaderVariableNameLength] = {};
		uint32_t uBinding = 0;
		uint32_t uByteSize = 0;
		uint32_t uMemberCount = 0;
	};

	// -------------------------------------------------------------------------
	// Resource variables of a compiled module
	// -------------------------------------------------------------------------
	// One descriptor variable of a SPIR-V module, together with the word of the
	// module that holds its descriptor set and its binding number. The compiler
	// uses these to apply the ENGINE's binding rules to the module, and then to
	// read the finished module back for reflection.
	//
	// A word index of k_nNoDecorationWordIndex means the module carries no such
	// decoration for that variable.
	// -------------------------------------------------------------------------
	static constexpr uint32_t k_nNoDecorationWordIndex = 0xFFFFFFFFu;

	// Storage class of a descriptor variable. A uniform block (a cbuffer in the
	// HLSL the shader writes) is a Uniform; a bindless texture or a sampler is a
	// UniformConstant; a storage buffer is a StorageBuffer.
	enum class SpirvStorageClass : int32_t
	{
		Unknown = 0,
		UniformConstant = 1,
		Uniform = 2,
		StorageBuffer = 3,
	};

	struct SpirvResourceVariable
	{
		uint32_t uVariableId = 0;
		ShaderResourceKind eKind = ShaderResourceKind::Unknown;
		SpirvStorageClass eStorageClass = SpirvStorageClass::Unknown;

		// Name of the variable. Two stages that declare the same resource share it,
		// which is what lets one binding number serve the whole pass.
		char Name[k_nMaxShaderVariableNameLength] = {};

		// Module words holding the decoration operands, so a caller can rewrite
		// them in place.
		uint32_t uDescriptorSetWordIndex = k_nNoDecorationWordIndex;
		uint32_t uBindingWordIndex = k_nNoDecorationWordIndex;
	};

	// Everything reflection knows about one compiled stage.
	struct ShaderStageReflection
	{
		ShaderStage eStage = ShaderStage::Vertex;
		char EntryPointName[k_nMaxShaderVariableNameLength] = {};

		uint32_t uInputCount = 0;
		uint32_t uOutputCount = 0;
		uint32_t uResourceCount = 0;

		// The uniform blocks the stage declares, and every member of all of them
		// (the first block owns the first uMemberCount of them, and so on).
		uint32_t uConstantBufferCount = 0;
		uint32_t uConstantBufferMemberCount = 0;

		// Size of the largest uniform block the stage declares: the number the
		// engine compares with the range it binds for one draw.
		uint32_t uLargestConstantBufferByteSize = 0;

		ShaderVariable Inputs[k_nMaxShaderInputCount];
		ShaderVariable Outputs[k_nMaxShaderOutputCount];
		ShaderResourceBinding Resources[k_nMaxShaderResourceCount];
		ShaderConstantBuffer ConstantBuffers[k_nMaxShaderConstantBufferCount];
		ShaderConstantBufferMember ConstantBufferMembers[k_nMaxShaderConstantBufferMemberCount];
	};

	// Number of uint32 values a reflection summary occupies when it is handed
	// across the engine boundary (see VspShader_GetStageReflectionSummary).
	static constexpr uint32_t k_nReflectionSummaryValueCount = 6;

	// Fills pOutValues with the summary counters in this order:
	//   [0] input count, [1] output count, [2] resource count,
	//   [3] uniform-block count, [4] largest uniform-block byte size,
	//   [5] reserved (0).
	void BuildReflectionSummary(const ShaderStageReflection& reflection, uint32_t* pOutValues);
}
