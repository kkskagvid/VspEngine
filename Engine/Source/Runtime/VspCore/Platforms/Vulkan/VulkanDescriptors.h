#pragma once

#include <vulkan/vulkan.h>

#include "Core/Core.h"

namespace Vsp
{
	class VulkanContext;
	class VulkanBuffer;

	// -------------------------------------------------------------------------
	// VulkanDescriptors
	// -------------------------------------------------------------------------
	// Functional unit owning the engine's one descriptor set:
	//   binding 0 = per-frame camera uniform buffer (dynamic offset),
	//   binding 1 = the per-draw constant buffer of the frame (dynamic offset),
	//   binding 2 = the 4096-slot array of sampled images,
	//   binding 3 = the one sampler every bindless texture is read with.
	//
	// Both uniform blocks are DYNAMIC: the buffer holds the block of every draw of
	// the frame, and playback passes the offset of the block a draw reads. That is
	// what replaced push constants - a draw still carries its own constants, but
	// they live in a buffer the engine owns instead of in the command stream.
	//
	// Images and the sampler are separate descriptors because that is the layout
	// an HLSL "Texture2D + SamplerState" pair compiles to: OpTypeImage and
	// OpTypeSampler, not a combined image sampler. Shaders name the resources
	// they read and never write a binding - HLSLCC numbers them to match this
	// layout (see Graphics/ShaderBindings.h).
	//
	// Create() writes the per-frame camera buffers and the draw-constant buffers;
	// textures arrive later through WriteTextureSlot, which is what a render
	// pipeline drives when it creates a texture through the wrapped graphics API.
	// Bindless is the only supported implementation - there is no fallback path.
	// Every function logs its own errors through the Log module and never throws.
	// -------------------------------------------------------------------------
	class VulkanDescriptors
	{
	public:
		static constexpr uint32 k_nMaxBindlessTextureCount = 4096;
		static constexpr uint32 k_nMaxDescriptorSetCount = 2;   // Frames in flight.

		~VulkanDescriptors();

		// Creates the layout, the shared sampler, the pool and uFrameCount sets
		// (max k_nMaxDescriptorSetCount) and writes the per-frame camera buffer and
		// the frame's draw-constant buffer. Both pointer arrays address uFrameCount
		// buffers (one per descriptor set). Every slot of the sampled-image array
		// starts out unwritten (the binding is partially bound), so textures can be
		// added while the engine runs.
		bool Create(
			const VulkanContext& context,
			uint32 uFrameCount,
			const VulkanBuffer* const* ppFrameCameraBuffers,
			const VulkanBuffer* const* ppFrameDrawConstantBuffers,
			const VulkanBuffer* const* ppFrameGlobalBuffers,
			const VulkanBuffer* const* ppFrameMaterialBuffers);

		// Writes one texture image into the given bindless slot of every
		// per-frame descriptor set. The caller must make sure the sets are not in
		// use (the backend waits for the device to go idle first).
		bool WriteTextureSlot(
			const VulkanContext& context,
			uint32 uBindlessSlot,
			VkImageView textureView);

		void Destroy(const VulkanContext& context);

		bool IsValid() const { return m_VkDescriptorSetLayout != VK_NULL_HANDLE; }
		VkDescriptorSetLayout GetLayout() const { return m_VkDescriptorSetLayout; }
		VkDescriptorSet GetSet(uint32 uFrameIndex) const { return m_VkDescriptorSets[uFrameIndex]; }
		uint32 GetFrameCount() const { return m_nSetCount; }

		VkSampler GetSampler() const { return m_VkSampler; }

	private:
		// Creates the sampler every bindless texture is read with: linear
		// filtering, clamped edges, no mip levels - the engine's 2D default.
		bool CreateSharedSampler(const VulkanContext& context);

		VkDescriptorSetLayout m_VkDescriptorSetLayout = VK_NULL_HANDLE;
		VkDescriptorPool m_VkDescriptorPool = VK_NULL_HANDLE;
		VkDescriptorSet m_VkDescriptorSets[k_nMaxDescriptorSetCount] = {};
		VkSampler m_VkSampler = VK_NULL_HANDLE;
		uint32 m_nSetCount = 0;
	};
}
