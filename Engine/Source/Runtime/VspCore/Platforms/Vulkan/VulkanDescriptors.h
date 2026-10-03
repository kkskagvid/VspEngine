#pragma once

#include <vulkan/vulkan.h>

#include "Core/Core.h"
#include "Graphics/ShaderBindings.h"

namespace Vsp
{
	class VulkanContext;
	class VulkanBuffer;

	// -------------------------------------------------------------------------
	// VulkanDescriptors
	// -------------------------------------------------------------------------
	// Functional unit owning the engine's one descriptor set. The set has
	// ShaderBindings::k_nMaxBindingSlotCount (1024) BINDING SLOTS, and the engine
	// owns the first ShaderBindings::k_nUserBlockBindingBase (8) of them:
	//
	//   binding 0 = per-frame camera uniform buffer (dynamic offset),
	//   binding 1 = the per-draw constant buffer of the frame (dynamic offset),
	//   binding 2 = the 4096-slot array of sampled images,
	//   binding 3 = the one sampler every bindless texture is read with,
	//   binding 4 = the material block of the frame (dynamic offset),
	//   binding 5 = the frame's globals (index and clock),
	//   binding 6 = the frame's lighting,
	//   binding 7 = the frame's shadow data,
	//
	// and bindings 8 .. 1023 are the BINDING SLOT POOL a shader's own constant
	// buffers land in. Every slot of the pool is a UNIFORM_BUFFER descriptor of the
	// SAME pooled user-block buffer at a different offset (slotOffset * 256): a
	// block with no name the engine knows is therefore a slot the pipeline writes,
	// not a shader that is refused. A slot nothing wrote reads zeros.
	//
	// The engine's uniform blocks are DYNAMIC where one buffer holds the block of
	// many draws (the camera, the per-draw block, the material block): playback
	// passes the offset of the block a draw reads. That is what replaced push
	// constants - a draw still carries its own constants, but they live in a buffer
	// the engine owns instead of in the command stream.
	//
	// Images and the sampler are separate descriptors because that is the layout
	// an HLSL "Texture2D + SamplerState" pair compiles to: OpTypeImage and
	// OpTypeSampler, not a combined image sampler. Shaders name the resources
	// they read and never write a binding - HLSLCC numbers them to match this
	// layout (see Graphics/ShaderBindings.h).
	//
	// Create() writes the per-frame camera buffers, the draw-constant buffers, the
	// material blocks, the frame's three blocks and every slot of the user block
	// pool; textures arrive later through WriteTextureSlot, which is what a render
	// pipeline drives when it creates a texture through the wrapped graphics API.
	// Bindless is the only supported implementation - there is no fallback path.
	// Every function logs its own errors through the Log module and never throws.
	// -------------------------------------------------------------------------
	class VulkanDescriptors
	{
	public:
		static constexpr uint32 k_nMaxBindlessTextureCount = 4096;
		static constexpr uint32 k_nMaxDescriptorSetCount = 2;   // Frames in flight.

		// Binding slots the set layout declares. It is the engine's whole binding
		// table (ShaderBindings.h), not a number of its own, so a shader's slot and
		// the layout can never disagree.
		static constexpr uint32 k_nBindingSlotCount = ShaderBindings::k_nMaxBindingSlotCount;

		// First binding slot of the pool a shader's own constant buffers land in.
		static constexpr uint32 k_nUserBlockBindingBase = ShaderBindings::k_nUserBlockBindingBase;

		// Binding slots the pool has.
		static constexpr uint32 k_nUserBlockSlotCount = ShaderBindings::k_nMaxUserBlockSlotCount;

		~VulkanDescriptors();

		// Creates the layout, the shared sampler, the pool and uFrameCount sets
		// (max k_nMaxDescriptorSetCount) and writes the per-frame camera buffer, the
		// frame's draw-constant buffer, its material block, its three global blocks
		// and every slot of the user block pool. Both pointer arrays address
		// uFrameCount buffers (one per descriptor set). Every slot of the
		// sampled-image array starts out unwritten (the binding is partially bound),
		// so textures can be added while the engine runs.
		bool Create(
			const VulkanContext& context,
			uint32 uFrameCount,
			const VulkanBuffer* const* ppFrameCameraBuffers,
			const VulkanBuffer* const* ppFrameDrawConstantBuffers,
			const VulkanBuffer* const* ppFrameGlobalBuffers,
			const VulkanBuffer* const* ppFrameMaterialBuffers,
			const VulkanBuffer* const* ppFrameUserBlockBuffers);

		// Writes one texture image into the given bindless slot of every
		// per-frame descriptor set. The caller must make sure the sets are not in
		// use (the backend waits for the device to go idle first).
		bool WriteTextureSlot(
			const VulkanContext& context,
			uint32 uBindlessSlot,
			VkImageView textureView,
			VkImageLayout eImageLayout = VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL);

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

		// Declares the binding slots: the engine's eight, then every slot of the
		// user block pool. Split out of Create() so the layout the engine declares
		// and the set it writes can be read as two steps.
		void BuildLayoutBindings(VkDescriptorSetLayoutBinding* pBindings) const;

		// Fills the binding flags array: only the sampled-image array is
		// partially bound.
		void BuildLayoutBindingFlags(VkDescriptorBindingFlags* pBindingFlags) const;

		VkDescriptorSetLayout m_VkDescriptorSetLayout = VK_NULL_HANDLE;
		VkDescriptorPool m_VkDescriptorPool = VK_NULL_HANDLE;
		VkDescriptorSet m_VkDescriptorSets[k_nMaxDescriptorSetCount] = {};
		VkSampler m_VkSampler = VK_NULL_HANDLE;
		uint32 m_nSetCount = 0;
	};
}
