#include "RuntimePCH.h"

#include "Core/Logging/Log.h"
#include "Graphics/Rhi/RhiTypes.h"
#include "Platforms/Vulkan/VulkanRenderTarget.h"
#include "Platforms/Vulkan/VulkanRHI.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "VulkanRenderTarget";

	VulkanRenderTarget::~VulkanRenderTarget()
	{
		// See VulkanBuffer: Destroy() is the explicit teardown path; the context
		// always outlives the target.
	}

	bool VulkanRenderTarget::HasStencilAspect(VkFormat eDepthFormat)
	{
		return eDepthFormat == VK_FORMAT_D32_SFLOAT_S8_UINT || eDepthFormat == VK_FORMAT_D24_UNORM_S8_UINT ||
			eDepthFormat == VK_FORMAT_D16_UNORM_S8_UINT || eDepthFormat == VK_FORMAT_S8_UINT;
	}

	bool VulkanRenderTarget::CreateImageView(
		const VulkanContext& context,
		VkImage vkImage,
		VkFormat eFormat,
		VkImageAspectFlags uAspectMask,
		uint32 uLayerCount,
		VkImageView& outView)
	{
		// A single-layer attachment is a plain 2D view; a MULTIVIEW one is a 2D
		// ARRAY view of exactly the layers the render pass addresses, which is what
		// a view mask writes into.
		VkImageViewCreateInfo viewCreateInfo = {};
		viewCreateInfo.sType = VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO;
		viewCreateInfo.image = vkImage;
		viewCreateInfo.viewType = (uLayerCount > 1u) ? VK_IMAGE_VIEW_TYPE_2D_ARRAY : VK_IMAGE_VIEW_TYPE_2D;
		viewCreateInfo.format = eFormat;
		viewCreateInfo.subresourceRange.aspectMask = uAspectMask;
		viewCreateInfo.subresourceRange.baseMipLevel = 0;
		viewCreateInfo.subresourceRange.levelCount = 1;
		viewCreateInfo.subresourceRange.baseArrayLayer = 0;
		viewCreateInfo.subresourceRange.layerCount = uLayerCount;

		if (vkCreateImageView(context.GetDevice(), &viewCreateInfo, nullptr, &outView) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkCreateImageView failed for a {}x{} attachment.", m_nWidth, m_nHeight);
			return false;
		}
		return true;
	}

	bool VulkanRenderTarget::CreateAttachment(
		const VulkanContext& context,
		VkFormat eFormat,
		VkImageUsageFlags uUsage,
		VkImageAspectFlags uAspectMask,
		uint32 uLayerCount,
		VkImage& outImage,
		VkDeviceMemory& outMemory,
		VkImageView& outView)
	{
		const VkDevice device = context.GetDevice();

		VkImageCreateInfo imageCreateInfo = {};
		imageCreateInfo.sType = VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO;
		imageCreateInfo.imageType = VK_IMAGE_TYPE_2D;
		imageCreateInfo.format = eFormat;
		imageCreateInfo.extent.width = m_nWidth;
		imageCreateInfo.extent.height = m_nHeight;
		imageCreateInfo.extent.depth = 1;
		imageCreateInfo.mipLevels = 1;
		// One layer per view: a MULTIVIEW target renders every view into its own
		// layer of the SAME image, which is what makes one pass produce them all.
		imageCreateInfo.arrayLayers = uLayerCount;
		imageCreateInfo.samples = VK_SAMPLE_COUNT_1_BIT;
		imageCreateInfo.tiling = VK_IMAGE_TILING_OPTIMAL;
		// SAMPLED is what makes the attachment readable by a shader afterwards:
		// that is the whole point of an offscreen target, and it is why the image
		// is created with both usages instead of being transitioned later.
		imageCreateInfo.usage = uUsage | VK_IMAGE_USAGE_SAMPLED_BIT;
		imageCreateInfo.sharingMode = VK_SHARING_MODE_EXCLUSIVE;
		imageCreateInfo.initialLayout = VK_IMAGE_LAYOUT_UNDEFINED;

		if (vkCreateImage(device, &imageCreateInfo, nullptr, &outImage) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkCreateImage failed for a {}x{} attachment (format {}).",
				m_nWidth, m_nHeight, static_cast<int32>(eFormat));
			return false;
		}

		VkMemoryRequirements memoryRequirements = {};
		vkGetImageMemoryRequirements(device, outImage, &memoryRequirements);

		VkMemoryAllocateInfo allocateInfo = {};
		allocateInfo.sType = VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO;
		allocateInfo.allocationSize = memoryRequirements.size;
		allocateInfo.memoryTypeIndex = context.FindMemoryTypeIndex(
			memoryRequirements.memoryTypeBits, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT);

		if (vkAllocateMemory(device, &allocateInfo, nullptr, &outMemory) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkAllocateMemory failed for a {}x{} attachment.", m_nWidth, m_nHeight);
			return false;
		}

		if (vkBindImageMemory(device, outImage, outMemory, 0) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkBindImageMemory failed for a {}x{} attachment.", m_nWidth, m_nHeight);
			return false;
		}

		return CreateImageView(context, outImage, eFormat, uAspectMask, uLayerCount, outView);
	}

	bool VulkanRenderTarget::Create(
		const VulkanContext& context,
		VkRenderPass vkRenderPass,
		uint32 uWidth,
		uint32 uHeight,
		uint32 uViewCount,
		VkFormat eColorFormat,
		VkFormat eDepthFormat)
	{
		if (vkRenderPass == VK_NULL_HANDLE)
		{
			LOG_ERROR(kLogTag, "A render target needs the offscreen render pass it belongs to.");
			return false;
		}
		if (uWidth == 0 || uHeight == 0)
		{
			LOG_ERROR(kLogTag, "A render target needs a size; {}x{} was asked for.", uWidth, uHeight);
			return false;
		}
		if (uViewCount == 0 || uViewCount > k_nMaxRenderTargetViewCount)
		{
			LOG_ERROR(kLogTag, "A render target has 1 to {} view(s); {} was asked for.",
				k_nMaxRenderTargetViewCount, uViewCount);
			return false;
		}
		if (IsValid())
		{
			LOG_ERROR(kLogTag, "This render target is already created.");
			return false;
		}

		m_VkRenderPass = vkRenderPass;
		m_nWidth = uWidth;
		m_nHeight = uHeight;
		m_nViewCount = uViewCount;
		m_eColorFormat = eColorFormat;
		m_eDepthFormat = eDepthFormat;

		// The colour attachment is what a post-processing pass samples and the
		// depth attachment is what a shadow map and a depth texture are read from.
		// The aspect mask follows from the format: a depth-stencil format needs
		// both aspects or the view is not usable as an attachment.
		const VkImageAspectFlags uDepthAspect = HasStencilAspect(eDepthFormat)
			? (VK_IMAGE_ASPECT_DEPTH_BIT | VK_IMAGE_ASPECT_STENCIL_BIT)
			: VK_IMAGE_ASPECT_DEPTH_BIT;

		// The colour image may also be COPIED OUT. A multiview target's views are
		// array LAYERS, and the engine's bindless array holds 2D images - one layer
		// per descriptor - so no shader can sample them; the only way to look at
		// what a per-view pass wrote is a copy, and a copy needs this usage bit
		// (VulkanValidation: "was created with ... COLOR_ATTACHMENT_BIT but requires
		// VK_IMAGE_USAGE_TRANSFER_SRC_BIT"). It costs nothing on a target that is
		// never copied.
		if (!CreateAttachment(context, eColorFormat,
			VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT | VK_IMAGE_USAGE_TRANSFER_SRC_BIT,
			VK_IMAGE_ASPECT_COLOR_BIT, m_nViewCount, m_VkColorImage, m_VkColorMemory, m_VkColorView))
		{
			return false;
		}
		if (!CreateAttachment(context, eDepthFormat, VK_IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT,
			uDepthAspect, m_nViewCount, m_VkDepthImage, m_VkDepthMemory, m_VkDepthView))
		{
			return false;
		}

		// The view a SAMPLER reads is a second view of the same depth image that
		// names the DEPTH aspect alone: a sampled view may not set the stencil
		// aspect, so a depth-stencil target needs the two views to be two.
		if (!CreateImageView(context, m_VkDepthImage, eDepthFormat,
			VK_IMAGE_ASPECT_DEPTH_BIT, m_nViewCount, m_VkDepthSampledView))
		{
			return false;
		}

		// The framebuffer supplies one view for every attachment the render pass
		// declares, in the pass's own order: colour first, depth second.
		const VkImageView attachments[] = { m_VkColorView, m_VkDepthView };

		VkFramebufferCreateInfo framebufferCreateInfo = {};
		framebufferCreateInfo.sType = VK_STRUCTURE_TYPE_FRAMEBUFFER_CREATE_INFO;
		framebufferCreateInfo.renderPass = m_VkRenderPass;
		framebufferCreateInfo.attachmentCount = 2;
		framebufferCreateInfo.pAttachments = attachments;
		framebufferCreateInfo.width = m_nWidth;
		framebufferCreateInfo.height = m_nHeight;
		// ONE LAYER. A framebuffer's layer count is the number of layers LAYERED
		// RENDERING pushes to, not the number of VIEWS: Vulkan requires it to be 1
		// for a render pass with a non-zero view mask, because the mask itself
		// selects the layer each view renders into. The attachments are array views
		// of m_nViewCount layers, which is where the views come from.
		framebufferCreateInfo.layers = 1;

		if (vkCreateFramebuffer(context.GetDevice(), &framebufferCreateInfo, nullptr, &m_VkFramebuffer) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkCreateFramebuffer failed for a {}x{}x{} view render target.",
				m_nWidth, m_nHeight, m_nViewCount);
			return false;
		}

		LOG_INFO(kLogTag, "Render target ready ({}x{}, {} view(s), colour format {}, depth format {}).",
			m_nWidth, m_nHeight, m_nViewCount, static_cast<int32>(eColorFormat), static_cast<int32>(eDepthFormat));
		return true;
	}

	bool VulkanRenderTarget::Recreate(
		const VulkanContext& context,
		VkRenderPass vkRenderPass,
		uint32 uWidth,
		uint32 uHeight)
	{
		if (!IsValid())
		{
			LOG_ERROR(kLogTag, "Cannot rebuild a render target that was never created.");
			return false;
		}
		if (vkRenderPass == VK_NULL_HANDLE)
		{
			LOG_ERROR(kLogTag, "Cannot rebuild a render target without the offscreen render pass it belongs to.");
			return false;
		}
		if (uWidth == 0 || uHeight == 0)
		{
			LOG_ERROR(kLogTag, "Cannot rebuild a render target at {}x{}.", uWidth, uHeight);
			return false;
		}

		// The size is what changed, so the attachments are rebuilt and the
		// framebuffer is remade around the new views. The render pass is the
		// engine's and is untouched: it does not depend on a target's size.
		DestroyAttachments(context);

		m_VkRenderPass = vkRenderPass;
		m_nWidth = uWidth;
		m_nHeight = uHeight;

		const VkImageAspectFlags uDepthAspect = HasStencilAspect(m_eDepthFormat)
			? (VK_IMAGE_ASPECT_DEPTH_BIT | VK_IMAGE_ASPECT_STENCIL_BIT)
			: VK_IMAGE_ASPECT_DEPTH_BIT;

		if (!CreateAttachment(context, m_eColorFormat, VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT,
			VK_IMAGE_ASPECT_COLOR_BIT, m_nViewCount, m_VkColorImage, m_VkColorMemory, m_VkColorView))
		{
			return false;
		}
		if (!CreateAttachment(context, m_eDepthFormat, VK_IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT,
			uDepthAspect, m_nViewCount, m_VkDepthImage, m_VkDepthMemory, m_VkDepthView))
		{
			return false;
		}
		if (!CreateImageView(context, m_VkDepthImage, m_eDepthFormat,
			VK_IMAGE_ASPECT_DEPTH_BIT, m_nViewCount, m_VkDepthSampledView))
		{
			return false;
		}

		if (m_VkFramebuffer != VK_NULL_HANDLE)
		{
			vkDestroyFramebuffer(context.GetDevice(), m_VkFramebuffer, nullptr);
			m_VkFramebuffer = VK_NULL_HANDLE;
		}

		const VkImageView attachments[] = { m_VkColorView, m_VkDepthView };

		VkFramebufferCreateInfo framebufferCreateInfo = {};
		framebufferCreateInfo.sType = VK_STRUCTURE_TYPE_FRAMEBUFFER_CREATE_INFO;
		framebufferCreateInfo.renderPass = m_VkRenderPass;
		framebufferCreateInfo.attachmentCount = 2;
		framebufferCreateInfo.pAttachments = attachments;
		framebufferCreateInfo.width = m_nWidth;
		framebufferCreateInfo.height = m_nHeight;
		framebufferCreateInfo.layers = 1;

		if (vkCreateFramebuffer(context.GetDevice(), &framebufferCreateInfo, nullptr, &m_VkFramebuffer) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkCreateFramebuffer failed while rebuilding a {}x{}x{} view render target.",
				m_nWidth, m_nHeight, m_nViewCount);
			return false;
		}
		return true;
	}

	void VulkanRenderTarget::DestroyAttachments(const VulkanContext& context)
	{
		const VkDevice device = context.GetDevice();

		if (m_VkColorView != VK_NULL_HANDLE) { vkDestroyImageView(device, m_VkColorView, nullptr); m_VkColorView = VK_NULL_HANDLE; }
		if (m_VkColorImage != VK_NULL_HANDLE) { vkDestroyImage(device, m_VkColorImage, nullptr); m_VkColorImage = VK_NULL_HANDLE; }
		if (m_VkColorMemory != VK_NULL_HANDLE) { vkFreeMemory(device, m_VkColorMemory, nullptr); m_VkColorMemory = VK_NULL_HANDLE; }

		if (m_VkDepthSampledView != VK_NULL_HANDLE) { vkDestroyImageView(device, m_VkDepthSampledView, nullptr); m_VkDepthSampledView = VK_NULL_HANDLE; }
		if (m_VkDepthView != VK_NULL_HANDLE) { vkDestroyImageView(device, m_VkDepthView, nullptr); m_VkDepthView = VK_NULL_HANDLE; }
		if (m_VkDepthImage != VK_NULL_HANDLE) { vkDestroyImage(device, m_VkDepthImage, nullptr); m_VkDepthImage = VK_NULL_HANDLE; }
		if (m_VkDepthMemory != VK_NULL_HANDLE) { vkFreeMemory(device, m_VkDepthMemory, nullptr); m_VkDepthMemory = VK_NULL_HANDLE; }
	}

	void VulkanRenderTarget::Destroy(const VulkanContext& context)
	{
		if (m_VkFramebuffer != VK_NULL_HANDLE)
		{
			vkDestroyFramebuffer(context.GetDevice(), m_VkFramebuffer, nullptr);
			m_VkFramebuffer = VK_NULL_HANDLE;
		}

		DestroyAttachments(context);

		m_VkRenderPass = VK_NULL_HANDLE;
		m_nWidth = 0;
		m_nHeight = 0;
		m_nViewCount = 1;
		m_eColorFormat = VK_FORMAT_UNDEFINED;
		m_eDepthFormat = VK_FORMAT_UNDEFINED;
	}
}
