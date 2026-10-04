#include "RuntimePCH.h"

#include "Core/Logging/Log.h"
#include "Graphics/ShaderBindings.h"
#include "Platforms/Vulkan/VulkanBuffer.h"
#include "Platforms/Vulkan/VulkanDescriptors.h"
#include "Platforms/Vulkan/VulkanRHI.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "VulkanDescriptors";

	// Range a slot of the user block pool covers, in bytes. It is the range the
	// engine binds EVERY block with (ShaderBindings::k_nDrawConstantBufferByteSize),
	// so a block that fits the per-draw range fits a pool slot too.
	static constexpr VkDeviceSize k_nUserBlockSlotByteSize =
		static_cast<VkDeviceSize>(ShaderBindings::k_nDrawConstantBufferByteSize);

	// How many descriptor writes one vkUpdateDescriptorSets call carries. A set
	// with many binding slots is written in batches of this size, because a single
	// large update is a shape drivers are not exercised with (see
	// VulkanDescriptors::Create).
	static constexpr uint32 k_nDescriptorWriteBatchSize = 128u;

	// The bindless capacity a device can actually hold. The RULE lives in the
	// binding table's own header (ShaderBindings::ChooseBindlessTextureCapacity):
	// a capacity is a property of the array the engine declares, not of the
	// backend that allocates it, and this class asks the engine rather than
	// spelling the rule a second time. The call stays because a backend that wants
	// to know what it can allocate should not have to reach past this class for it.
	uint32 VulkanDescriptors::ChooseTextureCapacity(
		uint32 uMaxPerStageSampledImages,
		uint32 uMaxDescriptorSetSampledImages)
	{
		return ShaderBindings::ChooseBindlessTextureCapacity(
			uMaxPerStageSampledImages, uMaxDescriptorSetSampledImages);
	}

	VulkanDescriptors::~VulkanDescriptors()
	{
		// See VulkanBuffer: Destroy() is the explicit teardown path; the
		// context always outlives the descriptor sets.
	}

	bool VulkanDescriptors::CreateSharedSampler(const VulkanContext& context)
	{
		VkSamplerCreateInfo samplerCreateInfo = {};
		samplerCreateInfo.sType = VK_STRUCTURE_TYPE_SAMPLER_CREATE_INFO;
		samplerCreateInfo.magFilter = VK_FILTER_LINEAR;
		samplerCreateInfo.minFilter = VK_FILTER_LINEAR;
		samplerCreateInfo.addressModeU = VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE;
		samplerCreateInfo.addressModeV = VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE;
		samplerCreateInfo.addressModeW = VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE;
		samplerCreateInfo.anisotropyEnable = VK_FALSE;
		samplerCreateInfo.maxAnisotropy = 1.0f;
		samplerCreateInfo.borderColor = VK_BORDER_COLOR_INT_OPAQUE_BLACK;
		samplerCreateInfo.unnormalizedCoordinates = VK_FALSE;
		samplerCreateInfo.compareEnable = VK_FALSE;
		samplerCreateInfo.compareOp = VK_COMPARE_OP_ALWAYS;
		samplerCreateInfo.mipmapMode = VK_SAMPLER_MIPMAP_MODE_LINEAR;
		samplerCreateInfo.mipLodBias = 0.0f;
		samplerCreateInfo.minLod = 0.0f;
		samplerCreateInfo.maxLod = 0.0f;

		if (vkCreateSampler(context.GetDevice(), &samplerCreateInfo, nullptr, &m_VkSampler) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "Failed to create the bindless sampler.");
			return false;
		}
		return true;
	}

	// -------------------------------------------------------------------------
	// The layout: the engine's eight bindings, then every slot of the pool
	// -------------------------------------------------------------------------
	// HLSL "Texture2D" maps to VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE and "SamplerState"
	// to VK_DESCRIPTOR_TYPE_SAMPLER, which is exactly what the engine's shaders
	// compile to. The engine's uniform blocks are UNIFORM_BUFFER_DYNAMIC where one
	// buffer holds the block of many draws; the frame's three blocks are static
	// because they do not change between the draws of one frame.
	//
	// Bindings 8..15 are the POOL and they are the same descriptor type: the
	// engine's own user block buffer, which is what a shader's own
	// CONSTANT_BUFFER(Mine) is read from. Declaring them makes the set exactly as
	// wide as the binding table says, so a shader can place a block at any slot of
	// the pool and the engine can bind it.
	uint32 VulkanDescriptors::BuildLayoutBindings(VkDescriptorSetLayoutBinding* pBindings) const
	{
		// The bindings the engine's set DECLARES, in the order it declares them.
		// They are every slot of the binding table except binding 2, which used to
		// hold the bindless array: the array now has a set of its own, and a
		// binding nothing reads is not declared at all.
		//
		// The engine's own resources come first, in binding order; the pool slots
		// follow. Every one is declared for BOTH programmable stages, so a shader
		// may read any of them from whichever stage needs it - a pipeline whose
		// shader reads a binding from a stage the layout does not cover is invalid.
		const uint32 k_nEngineResourceBindings[] =
		{
			ShaderBindings::k_nCameraUniformBuffer,          // 0
			ShaderBindings::k_nDrawConstantBuffer,           // 1
			ShaderBindings::k_nBindlessSampler,              // 3
			ShaderBindings::k_nPerMaterialUniformBuffer,     // 4
			ShaderBindings::k_nPerFrameUniformBuffer,        // 5
			ShaderBindings::k_nLightingUniformBuffer,        // 6
			ShaderBindings::k_nShadowUniformBuffer,          // 7
		};
		constexpr uint32 k_nEngineResourceCount =
			sizeof(k_nEngineResourceBindings) / sizeof(k_nEngineResourceBindings[0]);

		uint32 uBindingCount = 0;
		for (uint32 uResourceIndex = 0; uResourceIndex < k_nEngineResourceCount; ++uResourceIndex)
		{
			pBindings[uBindingCount].binding = k_nEngineResourceBindings[uResourceIndex];
			pBindings[uBindingCount].stageFlags = VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT;
			pBindings[uBindingCount].descriptorCount = 1;
			// The default every resource but the blocks is: overwritten below only
			// where the binding is a uniform buffer.
			pBindings[uBindingCount].descriptorType = VK_DESCRIPTOR_TYPE_SAMPLER;
			++uBindingCount;
		}

		// The engine's own blocks: the camera, the per-draw block and the material
		// block are DYNAMIC (one buffer holds the block of every draw, read through
		// an offset), and the frame's globals, lighting and shadow data are STATIC
		// because they do not change between the draws of one frame.
		pBindings[0].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC;
		pBindings[1].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC;
		pBindings[3].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC;
		pBindings[4].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER;
		pBindings[5].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER;
		pBindings[6].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER;

		for (uint32 uSlotIndex = 0; uSlotIndex < k_nUserBlockSlotCount; ++uSlotIndex)
		{
			// A slot of the pool: one uniform buffer, at the slot's OWN fixed
			// offset into the frame's user block buffer. It is a STATIC descriptor
			// rather than a dynamic one on purpose - a set with more than a
			// thousand DYNAMIC uniform buffers is a shape desktop drivers handle
			// badly (the Vulkan guarantee for dynamic uniform buffers is 8, and
			// AMDVLK aborts the descriptor write outright), while a static
			// descriptor per slot costs nothing: the offset is known when the
			// layout is written, because a slot's address is slotIndex * blockSize
			// and never moves.
			pBindings[uBindingCount].binding = k_nUserBlockBindingBase + uSlotIndex;
			pBindings[uBindingCount].stageFlags = VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT;
			pBindings[uBindingCount].descriptorCount = 1;
			pBindings[uBindingCount].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER;
			++uBindingCount;
		}

		return uBindingCount;
	}

	bool VulkanDescriptors::CreateBindlessSetLayout(const VulkanContext& context)
	{
		// THE ARRAY'S OWN SET. It has ONE binding - the sampled-image array - and
		// therefore satisfies Vulkan's rule that a variable-count binding is the
		// LAST binding of its set. The layout declares the CEILING (65535); the
		// count a set really has is stated when it is allocated (see Create).
		VkDescriptorSetLayoutBinding bindlessBinding = {};
		bindlessBinding.binding = ShaderBindings::k_nBindlessTextures;
		bindlessBinding.descriptorType = VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE;
		bindlessBinding.descriptorCount = k_nMaxBindlessTextureCount;
		bindlessBinding.stageFlags = VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT;

		// PARTIALLY BOUND: only the slots the engine actually created are written,
		// and shaders only index those. VARIABLE COUNT: the layout names the
		// ceiling, the allocation names the size.
		VkDescriptorBindingFlags bindlessFlag =
			VK_DESCRIPTOR_BINDING_PARTIALLY_BOUND_BIT |
			VK_DESCRIPTOR_BINDING_VARIABLE_DESCRIPTOR_COUNT_BIT;

		VkDescriptorSetLayoutBindingFlagsCreateInfo bindingFlagsCreateInfo = {};
		bindingFlagsCreateInfo.sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_BINDING_FLAGS_CREATE_INFO;
		bindingFlagsCreateInfo.bindingCount = k_nBindlessBindingCount;
		bindingFlagsCreateInfo.pBindingFlags = &bindlessFlag;

		VkDescriptorSetLayoutCreateInfo layoutCreateInfo = {};
		layoutCreateInfo.sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO;
		layoutCreateInfo.pNext = &bindingFlagsCreateInfo;
		layoutCreateInfo.bindingCount = k_nBindlessBindingCount;
		layoutCreateInfo.pBindings = &bindlessBinding;

		const VkResult eResult = vkCreateDescriptorSetLayout(
			context.GetDevice(), &layoutCreateInfo, nullptr, &m_VkBindlessDescriptorSetLayout);
		if (eResult != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "Failed to create the bindless texture set layout (VkResult {}).",
				static_cast<int32>(eResult));
			return false;
		}
		return true;
	}

	bool VulkanDescriptors::Create(
		const VulkanContext& context,
		uint32 uFrameCount,
		uint32 uTextureCapacity,
		const VulkanBuffer* const* ppFrameCameraBuffers,
		const VulkanBuffer* const* ppFrameDrawConstantBuffers,
		const VulkanBuffer* const* ppFrameGlobalBuffers,
		const VulkanBuffer* const* ppFrameMaterialBuffers,
		const VulkanBuffer* const* ppFrameUserBlockBuffers)
	{
		if (IsValid())
		{
			LOG_ERROR(kLogTag, "VulkanDescriptors are already created.");
			return false;
		}
		if (uFrameCount == 0 || uFrameCount > k_nMaxDescriptorSetCount ||
			ppFrameCameraBuffers == nullptr || ppFrameDrawConstantBuffers == nullptr ||
			ppFrameGlobalBuffers == nullptr || ppFrameMaterialBuffers == nullptr ||
			ppFrameUserBlockBuffers == nullptr)
		{
			LOG_ERROR(kLogTag, "Invalid descriptor set creation arguments.");
			return false;
		}

		// The ACTUAL bindless capacity this set is allocated with. It may be any
		// of the three the engine defines, and it may never exceed the ceiling the
		// layout declares - a set with more slots than its layout is invalid.
		if (uTextureCapacity == 0 || uTextureCapacity > k_nMaxBindlessTextureCount)
		{
			LOG_ERROR(kLogTag,
				"The bindless texture capacity {} is outside 1..{}; the descriptor sets were not created.",
				uTextureCapacity, k_nMaxBindlessTextureCount);
			return false;
		}

		const VkDevice device = context.GetDevice();
		if (!CreateSharedSampler(context))
		{
			return false;
		}

		// ---- SET 0: the layout the engine's shaders are numbered against ----
		// The array is the engine's OWN binding table, so the number of entries is
		// never a count declared here; it is what BuildLayoutBindings wrote, and it
		// has to be exactly the count the class says it declares.
		VkDescriptorSetLayoutBinding* pBindings =
			new VkDescriptorSetLayoutBinding[k_nEngineSetBindingCount]();

		const uint32 uLayoutBindingCount = BuildLayoutBindings(pBindings);
		if (uLayoutBindingCount != k_nEngineSetBindingCount)
		{
			LOG_ERROR(kLogTag,
				"The engine's set declares {} binding(s) but the binding table says {}; the layouts were not created.",
				uLayoutBindingCount, k_nEngineSetBindingCount);
			delete[] pBindings;
			return false;
		}

		VkDescriptorSetLayoutCreateInfo layoutCreateInfo = {};
		layoutCreateInfo.sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO;
		layoutCreateInfo.bindingCount = uLayoutBindingCount;
		layoutCreateInfo.pBindings = pBindings;

		const VkResult layoutResult =
			vkCreateDescriptorSetLayout(device, &layoutCreateInfo, nullptr, &m_VkDescriptorSetLayout);

		delete[] pBindings;

		if (layoutResult != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "Failed to create the engine descriptor set layout with {} binding(s).",
				uLayoutBindingCount);
			return false;
		}

		// ---- SET 1: the layout of the bindless texture array ----
		if (!CreateBindlessSetLayout(context))
		{
			return false;
		}

		// Pool: one set of EACH layout per frame in flight. The SAMPLED_IMAGE
		// descriptors are the bindless sets' whole reason for existing, so the pool
		// covers every slot of every one of them.
		VkDescriptorPoolSize poolSizes[4] = {};
		// The DYNAMIC uniform buffers are the three the engine binds with an
		// offset: the camera, the per-draw and the material block.
		poolSizes[0].type = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC;
		poolSizes[0].descriptorCount = uFrameCount * 3u;
		poolSizes[1].type = VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE;
		poolSizes[1].descriptorCount = uFrameCount * uTextureCapacity;
		poolSizes[2].type = VK_DESCRIPTOR_TYPE_SAMPLER;   // The engine's sampler binding.
		poolSizes[2].descriptorCount = uFrameCount;
		// The STATIC uniform buffers: the frame's globals, lighting and shadow
		// blocks, plus every slot of the user block pool - one descriptor per
		// binding slot, because a slot's address is fixed and needs no offset.
		poolSizes[3].type = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER;
		poolSizes[3].descriptorCount = uFrameCount * (3u + k_nUserBlockSlotCount);

		VkDescriptorPoolCreateInfo poolCreateInfo = {};
		poolCreateInfo.sType = VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO;
		// ONE SET OF EACH LAYOUT PER FRAME: the engine's set and the bindless set.
		poolCreateInfo.maxSets = uFrameCount * 2u;
		poolCreateInfo.poolSizeCount = 4;
		poolCreateInfo.pPoolSizes = poolSizes;

		if (vkCreateDescriptorPool(device, &poolCreateInfo, nullptr, &m_VkDescriptorPool) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "Failed to create the bindless descriptor pool.");
			return false;
		}

		// ---- SET 0 of every frame: one layout, no variable count ----
		VkDescriptorSetLayout engineLayouts[k_nMaxDescriptorSetCount] = {};
		for (uint32 uSetIndex = 0; uSetIndex < uFrameCount; ++uSetIndex)
		{
			engineLayouts[uSetIndex] = m_VkDescriptorSetLayout;
		}

		VkDescriptorSetAllocateInfo engineAllocateInfo = {};
		engineAllocateInfo.sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO;
		engineAllocateInfo.descriptorPool = m_VkDescriptorPool;
		engineAllocateInfo.descriptorSetCount = uFrameCount;
		engineAllocateInfo.pSetLayouts = engineLayouts;

		if (vkAllocateDescriptorSets(device, &engineAllocateInfo, m_VkDescriptorSets) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "Failed to allocate the engine's descriptor sets.");
			return false;
		}

		// ---- SET 1 of every frame: THE ACTUAL SIZE OF EACH, stated at allocation ----
		// The layout above only ever named the 65535 CEILING; this is where
		// 4096 / 8192 / 65535 is chosen for each set.
		//
		// The counts array has ONE ENTRY PER SET this call allocates: the Vulkan
		// spec requires descriptorSetCount here to match the allocate info's, and a
		// shorter array is read past its end (a set then gets a count of 0, and
		// every write into the binding is invalid).
		uint32 uVariableDescriptorCounts[k_nMaxDescriptorSetCount] = {};
		VkDescriptorSetLayout bindlessLayouts[k_nMaxDescriptorSetCount] = {};
		for (uint32 uSetIndex = 0; uSetIndex < uFrameCount; ++uSetIndex)
		{
			uVariableDescriptorCounts[uSetIndex] = uTextureCapacity;
			bindlessLayouts[uSetIndex] = m_VkBindlessDescriptorSetLayout;
		}

		VkDescriptorSetVariableDescriptorCountAllocateInfo variableCountInfo = {};
		variableCountInfo.sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_VARIABLE_DESCRIPTOR_COUNT_ALLOCATE_INFO;
		variableCountInfo.descriptorSetCount = uFrameCount;
		variableCountInfo.pDescriptorCounts = uVariableDescriptorCounts;

		VkDescriptorSetAllocateInfo bindlessAllocateInfo = {};
		bindlessAllocateInfo.sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO;
		bindlessAllocateInfo.pNext = &variableCountInfo;
		bindlessAllocateInfo.descriptorPool = m_VkDescriptorPool;
		bindlessAllocateInfo.descriptorSetCount = uFrameCount;
		bindlessAllocateInfo.pSetLayouts = bindlessLayouts;

		if (vkAllocateDescriptorSets(device, &bindlessAllocateInfo, m_VkBindlessDescriptorSets) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "Failed to allocate the {} bindless descriptor set(s).", uFrameCount);
			return false;
		}

		m_nSetCount = uFrameCount;
		m_nTextureCapacity = uTextureCapacity;


		// ---- The blocks every frame binds ----
		// The sampled-image array stays unwritten: the binding is partially bound,
		// so a shader may only index the slots WriteTextureSlot filled in.
		VkDescriptorImageInfo samplerInfo = {};
		samplerInfo.sampler = m_VkSampler;

		// One write per frame per resource of the ENGINE'S set: its seven remaining
		// resources plus one per pool slot. (The bindless array is set 1's, and it is
		// left unwritten on purpose.) Every write is built before it is submitted, so
		// one vkUpdateDescriptorSets call covers a whole frame's set.
		const uint32 uWriteCountPerFrame = ShaderBindings::k_nUserBlockBindingBase + k_nUserBlockSlotCount;
		VkWriteDescriptorSet* pWrites = new VkWriteDescriptorSet[uWriteCountPerFrame]();
		VkDescriptorBufferInfo* pBufferInfos = new VkDescriptorBufferInfo[uWriteCountPerFrame]();
		VkDescriptorImageInfo* pImageInfos = new VkDescriptorImageInfo[uWriteCountPerFrame]();

		for (uint32 uFrameIndex = 0; uFrameIndex < uFrameCount; ++uFrameIndex)
		{
			// Both blocks are bound with a dynamic offset, so the descriptor names
			// the whole buffer and the range ONE block covers - the offset the
			// frame playback passes selects which block of it is read.
			VkDescriptorBufferInfo cameraBufferInfo = {};
			cameraBufferInfo.buffer = ppFrameCameraBuffers[uFrameIndex]->GetBuffer();
			cameraBufferInfo.offset = 0;
			cameraBufferInfo.range = ppFrameCameraBuffers[uFrameIndex]->GetByteSize();

			VkDescriptorBufferInfo drawBufferInfo = {};
			drawBufferInfo.buffer = ppFrameDrawConstantBuffers[uFrameIndex]->GetBuffer();
			drawBufferInfo.offset = 0;
			drawBufferInfo.range = ShaderBindings::k_nDrawConstantBufferByteSize;

			// The material block of this frame, read through the dynamic offset the
			// playback passes for binding 4.
			VkDescriptorBufferInfo materialBufferInfo = {};
			materialBufferInfo.buffer = ppFrameMaterialBuffers[uFrameIndex]->GetBuffer();
			materialBufferInfo.offset = 0;
			materialBufferInfo.range = ShaderBindings::k_nDrawConstantBufferByteSize;

			// The frame's own three blocks: one buffer, three ranges, one binding
			// each - a block the engine fills itself and every draw of the frame
			// shares.
			const uint32 uGlobalBlockBindings[3] =
			{
				ShaderBindings::k_nPerFrameUniformBuffer,
				ShaderBindings::k_nLightingUniformBuffer,
				ShaderBindings::k_nShadowUniformBuffer,
			};

			uint32 uWriteIndex = 0;
			uint32 uBufferInfoIndex = 0;

			// binding 0: the camera block.
			pBufferInfos[uBufferInfoIndex] = cameraBufferInfo;
			pWrites[uWriteIndex].sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET;
			pWrites[uWriteIndex].dstSet = m_VkDescriptorSets[uFrameIndex];
			pWrites[uWriteIndex].dstBinding = ShaderBindings::k_nCameraUniformBuffer;
			pWrites[uWriteIndex].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC;
			pWrites[uWriteIndex].descriptorCount = 1;
			pWrites[uWriteIndex].pBufferInfo = &pBufferInfos[uBufferInfoIndex];
			++uWriteIndex;
			++uBufferInfoIndex;

			// binding 1: the per-draw block.
			pBufferInfos[uBufferInfoIndex] = drawBufferInfo;
			pWrites[uWriteIndex].sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET;
			pWrites[uWriteIndex].dstSet = m_VkDescriptorSets[uFrameIndex];
			pWrites[uWriteIndex].dstBinding = ShaderBindings::k_nDrawConstantBuffer;
			pWrites[uWriteIndex].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC;
			pWrites[uWriteIndex].descriptorCount = 1;
			pWrites[uWriteIndex].pBufferInfo = &pBufferInfos[uBufferInfoIndex];
			++uWriteIndex;
			++uBufferInfoIndex;

			// binding 3: the shared sampler. (The bindless array is not written
			// here: it belongs to the OTHER set, and it stays unwritten there because
			// the binding is partially bound - a shader may only index the slots
			// WriteTextureSlot filled in.)
			pImageInfos[0] = samplerInfo;
			pWrites[uWriteIndex].sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET;
			pWrites[uWriteIndex].dstSet = m_VkDescriptorSets[uFrameIndex];
			pWrites[uWriteIndex].dstBinding = ShaderBindings::k_nBindlessSampler;
			pWrites[uWriteIndex].descriptorType = VK_DESCRIPTOR_TYPE_SAMPLER;
			pWrites[uWriteIndex].descriptorCount = 1;
			pWrites[uWriteIndex].pImageInfo = &pImageInfos[0];
			++uWriteIndex;

			// binding 4: the material block of this frame.
			pBufferInfos[uBufferInfoIndex] = materialBufferInfo;
			pWrites[uWriteIndex].sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET;
			pWrites[uWriteIndex].dstSet = m_VkDescriptorSets[uFrameIndex];
			pWrites[uWriteIndex].dstBinding = ShaderBindings::k_nPerMaterialUniformBuffer;
			pWrites[uWriteIndex].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC;
			pWrites[uWriteIndex].descriptorCount = 1;
			pWrites[uWriteIndex].pBufferInfo = &pBufferInfos[uBufferInfoIndex];
			++uWriteIndex;
			++uBufferInfoIndex;

			// bindings 5, 6 and 7: the frame's globals, lighting and shadow blocks.
			for (uint32 uGlobalIndex = 0; uGlobalIndex < 3u; ++uGlobalIndex)
			{
				pBufferInfos[uBufferInfoIndex].buffer = ppFrameGlobalBuffers[uFrameIndex]->GetBuffer();
				pBufferInfos[uBufferInfoIndex].offset =
					static_cast<VkDeviceSize>(uGlobalIndex) * ShaderBindings::k_nDrawConstantBufferByteSize;
				pBufferInfos[uBufferInfoIndex].range = ShaderBindings::k_nDrawConstantBufferByteSize;

				pWrites[uWriteIndex].sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET;
				pWrites[uWriteIndex].dstSet = m_VkDescriptorSets[uFrameIndex];
				pWrites[uWriteIndex].dstBinding = uGlobalBlockBindings[uGlobalIndex];
				pWrites[uWriteIndex].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER;
				pWrites[uWriteIndex].descriptorCount = 1;
				pWrites[uWriteIndex].pBufferInfo = &pBufferInfos[uBufferInfoIndex];
				++uWriteIndex;
				++uBufferInfoIndex;
			}

			// bindings 8..15: one per pool slot, each naming the frame's user block
			// buffer at the slot's OWN fixed offset. A slot nothing wrote reads
			// zeros.
			for (uint32 uSlotIndex = 0; uSlotIndex < k_nUserBlockSlotCount; ++uSlotIndex)
			{
				pBufferInfos[uBufferInfoIndex].buffer = ppFrameUserBlockBuffers[uFrameIndex]->GetBuffer();
				// The slot's OWN address: a shader's block N lives at N * blockSize
				// of the frame's user block buffer, and the descriptor names it so
				// the shader does not have to be told an offset.
				pBufferInfos[uBufferInfoIndex].offset =
					static_cast<VkDeviceSize>(uSlotIndex) * k_nUserBlockSlotByteSize;
				pBufferInfos[uBufferInfoIndex].range = k_nUserBlockSlotByteSize;

				pWrites[uWriteIndex].sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET;
				pWrites[uWriteIndex].dstSet = m_VkDescriptorSets[uFrameIndex];
				pWrites[uWriteIndex].dstBinding = k_nUserBlockBindingBase + uSlotIndex;
				pWrites[uWriteIndex].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER;
				pWrites[uWriteIndex].descriptorCount = 1;
				pWrites[uWriteIndex].pBufferInfo = &pBufferInfos[uBufferInfoIndex];
				++uWriteIndex;
				++uBufferInfoIndex;
			}

			// The writes go out in BATCHES. One set is a thousand descriptors, and
			// a single update call of that size is a shape drivers are not
			// exercised with; a batch is still one call for the engine, and the
			// batching is invisible from outside because every write names the
			// same set.
			for (uint32 uFirstWrite = 0; uFirstWrite < uWriteIndex; uFirstWrite += k_nDescriptorWriteBatchSize)
			{
				const uint32 uBatchWriteCount =
					((uWriteIndex - uFirstWrite) < k_nDescriptorWriteBatchSize)
					? (uWriteIndex - uFirstWrite)
					: k_nDescriptorWriteBatchSize;

				vkUpdateDescriptorSets(device, uBatchWriteCount, pWrites + uFirstWrite, 0, nullptr);
			}
		}

		delete[] pWrites;
		delete[] pBufferInfos;
		delete[] pImageInfos;

		LOG_INFO(kLogTag,
			"Bindless descriptors ready ({} sampled-image slot(s) per set, layout ceiling {}, set 0: {} binding(s) "
			"for {} engine resource(s) and {} user block slot(s), set 1: the texture array; blocks of {} byte(s)).",
			m_nTextureCapacity, k_nMaxBindlessTextureCount, uLayoutBindingCount,
			ShaderBindings::k_nEngineResourceBindingCount - 1u, k_nUserBlockSlotCount,
			ShaderBindings::k_nDrawConstantBufferByteSize);
		return true;
	}

	bool VulkanDescriptors::WriteTextureSlot(
		const VulkanContext& context,
		uint32 uBindlessSlot,
		VkImageView textureView,
		VkImageLayout eImageLayout)
	{
		if (!IsValid() || m_nSetCount == 0)
		{
			LOG_ERROR(kLogTag, "Cannot write a texture slot before the descriptor sets exist.");
			return false;
		}
		// The check is against what THIS set actually has, not against the layout's
		// ceiling: writing slot 5000 of a 4096-slot set is a write the set does not
		// have, and the engine reports it by name instead of letting the driver see
		// it.
		if (textureView == VK_NULL_HANDLE)
		{
			LOG_ERROR(kLogTag, "A bindless texture slot needs an image view.");
			return false;
		}
		if (uBindlessSlot >= m_nTextureCapacity)
		{
			LOG_ERROR(kLogTag, "The bindless slot {} is outside the {} slot(s) this set was allocated with.",
				uBindlessSlot, m_nTextureCapacity);
			return false;
		}

		const VkDevice device = context.GetDevice();

		// The layout is the CALLER's: a colour attachment is published in
		// SHADER_READ_ONLY_OPTIMAL and a DEPTH attachment in
		// DEPTH_STENCIL_READ_ONLY_OPTIMAL, and a descriptor that names the wrong
		// one is a validation error rather than a wrong pixel.
		VkDescriptorImageInfo imageInfo = {};
		imageInfo.imageLayout = eImageLayout;
		imageInfo.imageView = textureView;

		VkWriteDescriptorSet writes[k_nMaxDescriptorSetCount] = {};
		for (uint32 uFrameIndex = 0; uFrameIndex < m_nSetCount; ++uFrameIndex)
		{
			writes[uFrameIndex].sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET;
			// The BINDLESS set, not the engine's: the array is set 1's only binding.
			writes[uFrameIndex].dstSet = m_VkBindlessDescriptorSets[uFrameIndex];
			writes[uFrameIndex].dstBinding = ShaderBindings::k_nBindlessTextures;
			writes[uFrameIndex].dstArrayElement = uBindlessSlot;
			writes[uFrameIndex].descriptorType = VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE;
			writes[uFrameIndex].descriptorCount = 1;
			writes[uFrameIndex].pImageInfo = &imageInfo;
		}

		vkUpdateDescriptorSets(device, m_nSetCount, writes, 0, nullptr);
		return true;
	}

	void VulkanDescriptors::Destroy(const VulkanContext& context)
	{
		const VkDevice device = context.GetDevice();

		if (m_VkSampler != VK_NULL_HANDLE) { vkDestroySampler(device, m_VkSampler, nullptr); m_VkSampler = VK_NULL_HANDLE; }
		// The pool owns the sets; the layouts outlive it.
		if (m_VkDescriptorPool != VK_NULL_HANDLE) { vkDestroyDescriptorPool(device, m_VkDescriptorPool, nullptr); m_VkDescriptorPool = VK_NULL_HANDLE; }
		if (m_VkDescriptorSetLayout != VK_NULL_HANDLE) { vkDestroyDescriptorSetLayout(device, m_VkDescriptorSetLayout, nullptr); m_VkDescriptorSetLayout = VK_NULL_HANDLE; }
		if (m_VkBindlessDescriptorSetLayout != VK_NULL_HANDLE) { vkDestroyDescriptorSetLayout(device, m_VkBindlessDescriptorSetLayout, nullptr); m_VkBindlessDescriptorSetLayout = VK_NULL_HANDLE; }
		m_nSetCount = 0;
		m_nTextureCapacity = 0;
	}
}
