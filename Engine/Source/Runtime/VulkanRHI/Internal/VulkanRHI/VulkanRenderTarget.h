#pragma once

#include <vulkan/vulkan.h>

#include "Core/Core.h"

namespace Vsp
{
	class VulkanContext;

	// -------------------------------------------------------------------------
	// VulkanRenderTarget
	// -------------------------------------------------------------------------
	// One OFFSCREEN render target: the colour image and the depth image a pass
	// draws into, and the framebuffer that ties them to the engine's offscreen
	// render pass.
	//
	// Both attachments always exist. The engine's render pass declares a colour
	// attachment and a depth attachment, and a VkFramebuffer has to supply a view
	// for every attachment that pass declares - so "a target without depth" would
	// be a second render pass and a second family of pipelines. Instead, the depth
	// attachment is always there and the RHI decides whether it is PUBLISHED as a
	// bindless texture a shader can read (RhiRenderTargetDescriptor::bHasDepth);
	// a colour-only target simply never has its depth sampled, which costs the
	// memory every 3D target needs anyway.
	//
	// The attachments END in the layout a shader reads them in - the colour in
	// SHADER_READ_ONLY_OPTIMAL and the depth in DEPTH_STENCIL_READ_ONLY_OPTIMAL -
	// because that is the render pass's finalLayout. A shader therefore samples
	// what the pass wrote with no explicit transition of its own, and the engine
	// never has to guess which layout an image is in.
	//
	// Every function logs its own errors through the Log module and never throws;
	// a creation failure leaves the object invalid, which IsValid() reports.
	// -------------------------------------------------------------------------
	class VulkanRenderTarget
	{
	public:
		~VulkanRenderTarget();

		// Creates both attachments and the framebuffer for them. RenderPass is
		// the offscreen render pass the renderer owns, and it has to be
		// COMPATIBLE with the one the swapchain declares: same attachment formats,
		// same sample count, same subpass attachment indices. That is what lets a
		// pipeline built for the window render into this target with no second
		// pipeline.
		//
		// uViewCount is how many VIEWS the target has: 1 is an ordinary target,
		// and more than 1 makes both attachments ARRAYS of that many layers and
		// makes vkRenderPass the MULTIVIEW pass of that view count (the caller
		// owns the pass, and it has to be the pass whose view mask addresses
		// exactly these layers).
		bool Create(
			const VulkanContext& context,
			VkRenderPass vkRenderPass,
			uint32 uWidth,
			uint32 uHeight,
			uint32 uViewCount,
			VkFormat eColorFormat,
			VkFormat eDepthFormat);

		// Rebuilds both attachments at a new size (a window resize) and returns
		// false when the new size is unusable. The old attachments are destroyed
		// first, so the caller must not have this target's views in flight.
		//
		// RenderPass is passed again rather than remembered: a resize can rebuild
		// the engine's offscreen render pass (a swapchain that came back with
		// different attachment formats), and the framebuffer has to be remade
		// against the pass that is current NOW, not the one that is gone.
		bool Recreate(const VulkanContext& context, VkRenderPass vkRenderPass, uint32 uWidth, uint32 uHeight);

		void Destroy(const VulkanContext& context);

		bool IsValid() const { return m_VkFramebuffer != VK_NULL_HANDLE; }

		VkFramebuffer GetFramebuffer() const { return m_VkFramebuffer; }

		// The render pass this target's framebuffer belongs to. For a MULTIVIEW
		// target it is the multiview pass of GetViewCount() views, which is what
		// the renderer opens the pass with.
		VkRenderPass GetRenderPass() const { return m_VkRenderPass; }

		// Views this target's attachments have (1 when it is not created).
		uint32 GetViewCount() const { return m_nViewCount; }
		VkImageView GetColorView() const { return m_VkColorView; }

		// The colour IMAGE itself, and the format it was created with. A caller
		// that copies one of its views back to the CPU (VulkanRenderer::
		// ReadRenderTargetViewPixel) needs the image rather than the view, because
		// the copy names ONE array layer; the format decides the byte order of the
		// pixels it reads, which is not the same on every device.
		VkImage GetColorImage() const { return m_VkColorImage; }
		VkFormat GetColorFormat() const { return m_eColorFormat; }

		// The view the FRAMEBUFFER names: a depth-stencil format needs both aspects.
		VkImageView GetDepthView() const { return m_VkDepthView; }

		// The view a SHADER reads. A depth-stencil image is sampled through a
		// DEPTH-ONLY view: Vulkan refuses a sampled view that sets the stencil
		// aspect as well (VUID-VkDescriptorImageInfo-imageView-01976), because a
		// sampler has nothing to do with stencil. It is a second view of the SAME
		// image, so nothing is copied and nothing is transitioned twice.
		VkImageView GetDepthSampledView() const { return m_VkDepthSampledView; }
		uint32 GetWidth() const { return m_nWidth; }
		uint32 GetHeight() const { return m_nHeight; }

		// The layout each attachment is in once a pass on this target has ended:
		// what a bindless descriptor naming the view has to declare.
		static constexpr VkImageLayout GetColorSampledLayout() { return VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL; }
		static constexpr VkImageLayout GetDepthSampledLayout() { return VK_IMAGE_LAYOUT_DEPTH_STENCIL_READ_ONLY_OPTIMAL; }

	private:
		// Creates one attachment (image, memory, view) at the target's size.
		bool CreateAttachment(
			const VulkanContext& context,
			VkFormat eFormat,
			VkImageUsageFlags uUsage,
			VkImageAspectFlags uAspectMask,
			uint32 uLayerCount,
			VkImage& outImage,
			VkDeviceMemory& outMemory,
			VkImageView& outView);

		// Creates ONE view of an image that already exists. The depth attachment
		// needs two - one for the framebuffer, one for a sampler - so the view
		// creation is a step of its own.
		bool CreateImageView(
			const VulkanContext& context,
			VkImage vkImage,
			VkFormat eFormat,
			VkImageAspectFlags uAspectMask,
			uint32 uLayerCount,
			VkImageView& outView);

		// True when a depth format also carries stencil, which is what decides
		// whether the framebuffer's view may set the stencil aspect.
		static bool HasStencilAspect(VkFormat eDepthFormat);

		void DestroyAttachments(const VulkanContext& context);

		// The render pass the framebuffer belongs to. It is owned by the renderer,
		// which outlives every target.
		VkRenderPass m_VkRenderPass = VK_NULL_HANDLE;

		VkImage m_VkColorImage = VK_NULL_HANDLE;
		VkDeviceMemory m_VkColorMemory = VK_NULL_HANDLE;
		VkImageView m_VkColorView = VK_NULL_HANDLE;

		VkImage m_VkDepthImage = VK_NULL_HANDLE;
		VkDeviceMemory m_VkDepthMemory = VK_NULL_HANDLE;
		VkImageView m_VkDepthView = VK_NULL_HANDLE;
		VkImageView m_VkDepthSampledView = VK_NULL_HANDLE;

		VkFramebuffer m_VkFramebuffer = VK_NULL_HANDLE;

		uint32 m_nWidth = 0;
		uint32 m_nHeight = 0;
		uint32 m_nViewCount = 1;
		VkFormat m_eColorFormat = VK_FORMAT_UNDEFINED;
		VkFormat m_eDepthFormat = VK_FORMAT_UNDEFINED;
	};
}
