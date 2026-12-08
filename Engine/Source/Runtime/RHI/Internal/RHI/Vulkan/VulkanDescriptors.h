#pragma once

#include <vulkan/vulkan.h>

#include "Core/Core.h"
#include "RHI/ShaderBindings.h"

namespace Vsp
{
	class VulkanContext;
	class VulkanBuffer;

	// -------------------------------------------------------------------------
	// VulkanDescriptors
	// -------------------------------------------------------------------------
	// Functional unit owning the engine's TWO descriptor sets. They are two because
	// the resources they hold answer to different rules:
	//
	// ---- SET 0, the engine's own (ShaderBindings::k_nDescriptorSet) ----
	// ShaderBindings::k_nMaxBindingSlotCount (16) BINDING SLOTS, of which the
	// engine owns the first ShaderBindings::k_nUserBlockBindingBase (8):
	//
	//   binding 0 = per-frame camera uniform buffer (dynamic offset),
	//   binding 1 = the per-draw constant buffer of the frame (dynamic offset),
	//   binding 3 = the one sampler every bindless texture is read with,
	//   binding 4 = the material block of the frame (dynamic offset),
	//   binding 5 = the frame's globals (index and clock),
	//   binding 6 = the frame's lighting,
	//   binding 7 = the frame's shadow data,
	//
	// and bindings 8 .. 15 are the BINDING SLOT POOL a shader's own constant
	// buffers land in. Every slot of the pool is a UNIFORM_BUFFER descriptor of the
	// SAME pooled user-block buffer at a different offset (slotOffset * 256): a
	// block with no name the engine knows is therefore a slot the pipeline writes,
	// not a shader that is refused. A slot nothing wrote reads zeros.
	//
	// Binding 2 is NOT DECLARED. It used to hold the bindless sampled-image array;
	// that array now has a set of its own, and a binding nothing reads is not
	// declared at all. The number is simply absent from the layout rather than
	// re-used, because a binding number is a contract with every compiled shader.
	//
	// ---- SET 1, the bindless array (ShaderBindings::k_nBindlessDescriptorSet) ----
	// ONE binding - the array itself - and therefore no numbering question at all.
	// Its LAYOUT declares the upper limit k_nMaxBindlessTextureCount (65535),
	// because a layout describes the largest set that could exist. The count a set
	// ACTUALLY has is chosen when the set is ALLOCATED
	// (VkDescriptorSetVariableDescriptorCountAllocateInfo), and it is one of the
	// three capacities ChooseTextureCapacity picks from the device's own limits:
	// 4096, 8192 or 65535. So the layout is always as wide as the engine could
	// ever need, while the memory a device pays for is the size it was asked for.
	//
	// THE ARRAY IS A SET OF ITS OWN BECAUSE VULKAN SAYS SO: a variable-count
	// binding has to be the LAST (here: the only) binding of its descriptor set,
	// so it cannot sit at binding 2 of the engine's set beside the pool.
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
		// The UPPER LIMIT of the bindless sampled-image array: the descriptorCount
		// the BINDLESS set's LAYOUT declares for its one binding, which is the
		// engine's ONE variable-count binding. 65535 is the largest a Vulkan
		// descriptor array may be, so it is the layout's ceiling, never a promise
		// that a set holds that many.
		static constexpr uint32 k_nMaxBindlessTextureCount = ShaderBindings::k_nMaxBindlessTextureCount;

		// The DEFAULT capacities a bindless set may be allocated with (the same
		// ladder ShaderBindings.h documents). The ladder a RUN uses is configuration
		// (engine.yaml graphics.bindlessCapacities) and the renderer passes the
		// chosen capacity to Create(); a capacity is a property of the array the
		// engine declares, not of the Vulkan backend that allocates it, so these
		// are repeated here only so a caller names one place. ChooseTextureCapacity
		// stays as the DEFAULT-ladder helper; the renderer's runtime chooser is in
		// VulkanRenderer::Initialize.
		static constexpr uint32 k_nBindlessTextureCapacitySmall = ShaderBindings::k_nBindlessTextureCapacitySmall;
		static constexpr uint32 k_nBindlessTextureCapacityMedium = ShaderBindings::k_nBindlessTextureCapacityMedium;
		static constexpr uint32 k_nBindlessTextureCapacityLarge = ShaderBindings::k_nBindlessTextureCapacityLarge;

		// CAPACITY, not policy: the descriptor sets are fixed arrays, so this is
		// the most frames in flight the sets can be built for. The configured
		// count (engine.yaml graphics.framesInFlight) is clamped to it by the
		// renderer before Create() runs.
		static constexpr uint32 k_nMaxDescriptorSetCount = 4;

		// Binding SLOTS the engine's whole binding table has (ShaderBindings.h). It
		// is what a user block slot index is checked against.
		static constexpr uint32 k_nBindingSlotCount = ShaderBindings::k_nMaxBindingSlotCount;

		// Bindings the ENGINE'S set DECLARES: its seven remaining resources and
		// every slot of the user block pool. It is one fewer than the binding table,
		// because the slot the bindless array used to hold (binding 2) is not
		// declared at all now that the array has a set of its own.
		static constexpr uint32 k_nEngineSetBindingCount =
			(ShaderBindings::k_nEngineResourceBindingCount - 1u) + ShaderBindings::k_nMaxUserBlockSlotCount;

		// Bindings the BINDLESS set's layout declares: the array, and nothing else.
		static constexpr uint32 k_nBindlessBindingCount = 1;

		// First binding slot of the pool a shader's own constant buffers land in.
		static constexpr uint32 k_nUserBlockBindingBase = ShaderBindings::k_nUserBlockBindingBase;

		// Binding slots the pool has.
		static constexpr uint32 k_nUserBlockSlotCount = ShaderBindings::k_nMaxUserBlockSlotCount;

		~VulkanDescriptors();

		// Creates BOTH layouts, the shared sampler, one pool and uFrameCount sets of
		// EACH layout (max k_nMaxDescriptorSetCount per layout) and writes the
		// per-frame camera buffer, the frame's draw-constant buffer, its material
		// block, its three global blocks and every slot of the user block pool. Both
		// pointer arrays address uFrameCount buffers (one per descriptor set). Every
		// slot of the sampled-image array starts out unwritten (the binding is
		// partially bound), so textures can be added while the engine runs.
		//
		// uTextureCapacity is the ACTUAL size of the bindless array in every set
		// this creates, and has to be one of the three capacities above - the
		// layout's ceiling is what it may not exceed. It is what the pool is sized
		// for and what WriteTextureSlot checks a slot against.
		bool Create(
			const VulkanContext& context,
			uint32 uFrameCount,
			uint32 uTextureCapacity,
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

		// The capacity a bindless set may be allocated with, chosen from the
		// device's own limits: the largest of the three the device can hold, or 0
		// when the device cannot hold even the smallest - which is a device this
		// bindless-only engine cannot run on.
		static uint32 ChooseTextureCapacity(
			uint32 uMaxPerStageSampledImages,
			uint32 uMaxDescriptorSetSampledImages);

		bool IsValid() const
		{
			return m_VkDescriptorSetLayout != VK_NULL_HANDLE && m_VkBindlessDescriptorSetLayout != VK_NULL_HANDLE;
		}

		// The layout of SET 0: the engine's own resources and the user block pool.
		VkDescriptorSetLayout GetLayout() const { return m_VkDescriptorSetLayout; }

		// The layout of SET 1: the bindless texture array, and nothing else. A
		// pipeline layout has to name BOTH, in set order.
		VkDescriptorSetLayout GetBindlessLayout() const { return m_VkBindlessDescriptorSetLayout; }

		VkDescriptorSet GetSet(uint32 uFrameIndex) const { return m_VkDescriptorSets[uFrameIndex]; }

		// SET 1 for one frame in flight: the set the bindless array lives in.
		VkDescriptorSet GetBindlessSet(uint32 uFrameIndex) const { return m_VkBindlessDescriptorSets[uFrameIndex]; }
		uint32 GetFrameCount() const { return m_nSetCount; }

		VkSampler GetSampler() const { return m_VkSampler; }

		// The ACTUAL number of sampled-image slots every set this object allocated
		// has. It is what a bindless slot is checked against, so a texture can
		// never be written into a slot the set does not have.
		uint32 GetTextureCapacity() const { return m_nTextureCapacity; }

	private:
		// Creates the sampler every bindless texture is read with: linear
		// filtering, clamped edges, no mip levels - the engine's 2D default.
		bool CreateSharedSampler(const VulkanContext& context);

		// Declares the binding slots of the ENGINE'S set: its seven resources, then
		// every slot of the user block pool, packed into as many entries as it
		// declares (binding 2 is absent). Split out of Create() so the layout the
		// engine declares and the set it writes can be read as two steps. Returns
		// the number of entries it wrote.
		uint32 BuildLayoutBindings(VkDescriptorSetLayoutBinding* pBindings) const;

		// Creates the layout of the BINDLESS set: one binding, the sampled-image
		// array, partially bound and variable-count. Its own step because it is a
		// different set with a different rule (see the class comment).
		bool CreateBindlessSetLayout(const VulkanContext& context);

		VkDescriptorSetLayout m_VkDescriptorSetLayout = VK_NULL_HANDLE;
		VkDescriptorSetLayout m_VkBindlessDescriptorSetLayout = VK_NULL_HANDLE;
		VkDescriptorPool m_VkDescriptorPool = VK_NULL_HANDLE;
		VkDescriptorSet m_VkDescriptorSets[k_nMaxDescriptorSetCount] = {};
		VkDescriptorSet m_VkBindlessDescriptorSets[k_nMaxDescriptorSetCount] = {};
		VkSampler m_VkSampler = VK_NULL_HANDLE;
		uint32 m_nSetCount = 0;
		uint32 m_nTextureCapacity = 0;
	};
}
