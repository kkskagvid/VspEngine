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
	// with a thousand binding slots is written in batches of this size, because a
	// single thousand-descriptor update is a shape drivers are not exercised with
	// (see VulkanDescriptors::Create).
	static constexpr uint32 k_nDescriptorWriteBatchSize = 128u;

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
	// Bindings 8..1023 are the POOL and they are the same descriptor type: the
	// engine's own user block buffer, which is what a shader's own
	// CONSTANT_BUFFER(Mine) is read from. Declaring them makes the set exactly as
	// wide as the binding table says, so a shader can place a block at any slot of
	// the pool and the engine can bind it.
	void VulkanDescriptors::BuildLayoutBindings(VkDescriptorSetLayoutBinding* pBindings) const
	{
		for (uint32 uBindingIndex = 0; uBindingIndex < k_nBindingSlotCount; ++uBindingIndex)
		{
			pBindings[uBindingIndex].binding = uBindingIndex;
			// The engine's set is declared for both programmable stages, so a
			// shader may read any of its bindings from whichever stage needs it -
			// a pipeline whose shader reads a binding from a stage the layout does
			// not cover is invalid.
			pBindings[uBindingIndex].stageFlags = VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT;
			pBindings[uBindingIndex].descriptorCount = 1;

			if (uBindingIndex >= k_nUserBlockBindingBase)
			{
				// A slot of the pool: one uniform buffer, at the slot's OWN fixed
				// offset into the frame's user block buffer. It is a STATIC
				// descriptor rather than a dynamic one on purpose - a set with
				// more than a thousand DYNAMIC uniform buffers is a shape desktop
				// drivers handle badly (the Vulkan guarantee for dynamic uniform
				// buffers is 8, and AMDVLK aborts the descriptor write outright),
				// while a static descriptor per slot costs nothing: the offset is
				// known when the layout is written, because a slot's address is
				// slotIndex * blockSize and never moves.
				pBindings[uBindingIndex].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER;
			}
		}

		pBindings[ShaderBindings::k_nCameraUniformBuffer].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC;
		pBindings[ShaderBindings::k_nDrawConstantBuffer].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC;

		pBindings[ShaderBindings::k_nBindlessTextures].descriptorType = VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE;
		pBindings[ShaderBindings::k_nBindlessTextures].descriptorCount = k_nMaxBindlessTextureCount;

		pBindings[ShaderBindings::k_nBindlessSampler].descriptorType = VK_DESCRIPTOR_TYPE_SAMPLER;

		// The engine's own blocks beside the camera: the material block is read
		// through a dynamic offset like the per-draw block (one slot per draw), and
		// the frame's globals, lighting and shadow data are bound statically
		// because they do not change between the draws of one frame.
		pBindings[ShaderBindings::k_nPerMaterialUniformBuffer].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC;
		pBindings[ShaderBindings::k_nPerFrameUniformBuffer].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER;
		pBindings[ShaderBindings::k_nLightingUniformBuffer].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER;
		pBindings[ShaderBindings::k_nShadowUniformBuffer].descriptorType = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER;
	}

	// One flag entry per layout binding: the bindless array is partially bound
	// (only the slots the engine actually created are written, and shaders only
	// index those), everything else is a single descriptor.
	void VulkanDescriptors::BuildLayoutBindingFlags(VkDescriptorBindingFlags* pBindingFlags) const
	{
		for (uint32 uBindingIndex = 0; uBindingIndex < k_nBindingSlotCount; ++uBindingIndex)
		{
			pBindingFlags[uBindingIndex] = 0;
		}
		pBindingFlags[ShaderBindings::k_nBindlessTextures] = VK_DESCRIPTOR_BINDING_PARTIALLY_BOUND_BIT;
	}

	bool VulkanDescriptors::Create(
		const VulkanContext& context,
		uint32 uFrameCount,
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

		const VkDevice device = context.GetDevice();
		if (!CreateSharedSampler(context))
		{
			return false;
		}

		// The layout the engine's shaders are numbered against. The arrays are the
		// engine's OWN binding table, so the count is never a number declared here.
		VkDescriptorSetLayoutBinding* pBindings =
			new VkDescriptorSetLayoutBinding[k_nBindingSlotCount]();
		VkDescriptorBindingFlags* pBindingFlags =
			new VkDescriptorBindingFlags[k_nBindingSlotCount]();

		BuildLayoutBindings(pBindings);
		BuildLayoutBindingFlags(pBindingFlags);

		VkDescriptorSetLayoutBindingFlagsCreateInfo bindingFlagsCreateInfo = {};
		bindingFlagsCreateInfo.sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_BINDING_FLAGS_CREATE_INFO;
		bindingFlagsCreateInfo.bindingCount = k_nBindingSlotCount;
		bindingFlagsCreateInfo.pBindingFlags = pBindingFlags;

		VkDescriptorSetLayoutCreateInfo layoutCreateInfo = {};
		layoutCreateInfo.sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO;
		layoutCreateInfo.pNext = &bindingFlagsCreateInfo;
		layoutCreateInfo.bindingCount = k_nBindingSlotCount;
		layoutCreateInfo.pBindings = pBindings;

		const VkResult layoutResult =
			vkCreateDescriptorSetLayout(device, &layoutCreateInfo, nullptr, &m_VkDescriptorSetLayout);

		delete[] pBindings;
		delete[] pBindingFlags;

		if (layoutResult != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "Failed to create the bindless descriptor set layout with {} binding slot(s).",
				k_nBindingSlotCount);
			return false;
		}

		// Pool: one set per frame in flight. Each bindless set carries the full
		// sampled-image array, so the pool limit must cover every slot.
		VkDescriptorPoolSize poolSizes[4] = {};
		// The DYNAMIC uniform buffers are the three the engine binds with an
		// offset: the camera, the per-draw and the material block.
		poolSizes[0].type = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC;
		poolSizes[0].descriptorCount = uFrameCount * 3u;
		poolSizes[1].type = VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE;
		poolSizes[1].descriptorCount = uFrameCount * k_nMaxBindlessTextureCount;
		poolSizes[2].type = VK_DESCRIPTOR_TYPE_SAMPLER;   // The engine's sampler binding.
		poolSizes[2].descriptorCount = uFrameCount;
		// The STATIC uniform buffers: the frame's globals, lighting and shadow
		// blocks, plus every slot of the user block pool - one descriptor per
		// binding slot, because a slot's address is fixed and needs no offset.
		poolSizes[3].type = VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER;
		poolSizes[3].descriptorCount = uFrameCount * (3u + k_nUserBlockSlotCount);

		VkDescriptorPoolCreateInfo poolCreateInfo = {};
		poolCreateInfo.sType = VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO;
		poolCreateInfo.maxSets = uFrameCount;
		poolCreateInfo.poolSizeCount = 4;
		poolCreateInfo.pPoolSizes = poolSizes;

		if (vkCreateDescriptorPool(device, &poolCreateInfo, nullptr, &m_VkDescriptorPool) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "Failed to create the bindless descriptor pool.");
			return false;
		}

		VkDescriptorSetLayout layouts[k_nMaxDescriptorSetCount] =
		{
			m_VkDescriptorSetLayout,
			m_VkDescriptorSetLayout,
		};

		VkDescriptorSetAllocateInfo allocateInfo = {};
		allocateInfo.sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO;
		allocateInfo.descriptorPool = m_VkDescriptorPool;
		allocateInfo.descriptorSetCount = uFrameCount;
		allocateInfo.pSetLayouts = layouts;

		if (vkAllocateDescriptorSets(device, &allocateInfo, m_VkDescriptorSets) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "Failed to allocate the bindless descriptor sets.");
			return false;
		}
		m_nSetCount = uFrameCount;


		// ---- The blocks every frame binds ----
		// The sampled-image array stays unwritten: the binding is partially bound,
		// so a shader may only index the slots WriteTextureSlot filled in.
		VkDescriptorImageInfo samplerInfo = {};
		samplerInfo.sampler = m_VkSampler;

		// One write per frame per resource: the engine's eight plus one per pool
		// slot. Every write is built before it is submitted, so one
		// vkUpdateDescriptorSets call covers a whole frame's set.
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

			// binding 2: the bindless sampled-image array, left unwritten (partially
			// bound), and binding 3: the shared sampler.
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

			// bindings 8..1023: one per pool slot, all naming the SAME user block
			// buffer at offset 0 - which SLOT a draw reads is the DYNAMIC offset
			// playback passes (slotOffset * slotRange), so every pool slot can be
			// read from one descriptor. A slot nothing wrote reads zeros.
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
			"Bindless descriptors ready ({} sampled-image slots, {} binding slot(s): {} engine resource(s) "
			"and {} user block slot(s), blocks of {} byte(s)).",
			k_nMaxBindlessTextureCount, k_nBindingSlotCount, k_nUserBlockBindingBase, k_nUserBlockSlotCount,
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
		if (uBindlessSlot >= k_nMaxBindlessTextureCount || textureView == VK_NULL_HANDLE)
		{
			LOG_ERROR(kLogTag, "Invalid bindless texture slot write.");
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
			writes[uFrameIndex].dstSet = m_VkDescriptorSets[uFrameIndex];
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
		if (m_VkDescriptorPool != VK_NULL_HANDLE) { vkDestroyDescriptorPool(device, m_VkDescriptorPool, nullptr); m_VkDescriptorPool = VK_NULL_HANDLE; }
		if (m_VkDescriptorSetLayout != VK_NULL_HANDLE) { vkDestroyDescriptorSetLayout(device, m_VkDescriptorSetLayout, nullptr); m_VkDescriptorSetLayout = VK_NULL_HANDLE; }
		m_nSetCount = 0;
	}
}
