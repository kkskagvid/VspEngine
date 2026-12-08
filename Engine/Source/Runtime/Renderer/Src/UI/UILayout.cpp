#include "Core/RuntimePCH.h"

#include <cstring>
#include <new>

#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/EngineServices.h"
#include "Core/Logging/Log.h"
#include "Core/String/String.h"
#include "Renderer/UI/Font.h"
#include "Renderer/UI/NativeUiSettings.h"
#include "Renderer/UI/TextSystem.h"
#include "Renderer/UI/UILayout.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "UILayout";

	// Rounds a measured/fixed size to a sane non-negative number.
	static float SanitizeSize(float fValue)
	{
		return (fValue > 0.0f) ? fValue : 0.0f;
	}

	// -------------------------------------------------------------------------
	// UILayout::Impl
	// -------------------------------------------------------------------------
	// The whole retained tree. It lives here so the public header names only the
	// handles and properties a caller works with.
	// -------------------------------------------------------------------------
	struct UILayout::Impl
	{
		// One retained widget. Every field is what the tree needs to measure,
		// arrange and paint it; children are handles, never raw pointers, so the
		// slot array can grow without invalidating anything.
		struct Widget
		{
			uint32 uGeneration = 0;
			bool bIsAlive = false;

			UiWidgetType eType = UiWidgetType::Panel;
			LayoutHandle hParent = k_nInvalidLayoutHandle;
			ArrayList<LayoutHandle> Children;

			// -------- Properties --------
			bool bIsVisible = true;
			UiSizeMode eWidthMode = UiSizeMode::Auto;
			float fWidthValue = 0.0f;
			UiSizeMode eHeightMode = UiSizeMode::Auto;
			float fHeightValue = 0.0f;
			float fPaddingLeft = 0.0f;
			float fPaddingTop = 0.0f;
			float fPaddingRight = 0.0f;
			float fPaddingBottom = 0.0f;
			float fSpacing = 0.0f;
			UiLayoutDirection eDirection = UiLayoutDirection::Vertical;
			UiColor Color;
			float fCornerRadius = 0.0f;
			uint32 uFontHandle = 0;
			uint32 uTextureId = 0;
			uint32 uTextOffset = 0;
			uint32 uTextLength = 0;

			// -------- Layout results --------
			float fMeasuredWidth = 0.0f;
			float fMeasuredHeight = 0.0f;
			UiRect Bounds;
		};

		// One queued property write of the update batch.
		struct PendingUpdate
		{
			LayoutHandle hWidget = k_nInvalidLayoutHandle;
			UiPropertyId eProperty = UiPropertyId::Visible;
			float fFloatValue = 0.0f;
			uint32 uValueA = 0;
			uint32 uValueB = 0;
			UiColor Color;
		};

		ArrayList<Widget> Widgets;
		ArrayList<PendingUpdate> PendingUpdates;
		ArrayList<char> TextPool;

		LayoutHandle hRoot = k_nInvalidLayoutHandle;
		bool bIsLayoutDirty = true;

		// -------- Policy read from ui-native.yaml (layout section) --------
		// A new widget starts from these; they are the project's defaults, not
		// numbers invented by this file.
		float fDefaultPaddingLeft = 0.0f;
		float fDefaultPaddingTop = 0.0f;
		float fDefaultPaddingRight = 0.0f;
		float fDefaultPaddingBottom = 0.0f;
		float fDefaultSpacing = 0.0f;
		UiSizeMode eDefaultWidthMode = UiSizeMode::Auto;
		float fDefaultWidthValue = 0.0f;
		UiSizeMode eDefaultHeightMode = UiSizeMode::Auto;
		float fDefaultHeightValue = 0.0f;
		uint32 uMaxWidgetCount = 0;
		uint32 uTextPoolByteSize = 0;

		// -------- Handles --------
		static LayoutHandle MakeHandle(uint32 uIndex, uint32 uGeneration)
		{
			return (static_cast<LayoutHandle>(uGeneration) << 32)
				| static_cast<LayoutHandle>(uIndex + 1u);
		}

		static bool DecodeHandle(LayoutHandle hWidget, uint32& outIndex, uint32& outGeneration)
		{
			if (hWidget == k_nInvalidLayoutHandle)
			{
				return false;
			}
			const uint32 uRawIndex = static_cast<uint32>(hWidget & 0xFFFFFFFFull);
			const uint32 uGeneration = static_cast<uint32>(hWidget >> 32);
			if (uRawIndex == 0 || uGeneration == 0)
			{
				return false;
			}
			outIndex = uRawIndex - 1u;
			outGeneration = uGeneration;
			return true;
		}

		Widget* FindWidget(LayoutHandle hWidget)
		{
			uint32 uIndex = 0;
			uint32 uGeneration = 0;
			if (!DecodeHandle(hWidget, uIndex, uGeneration) || uIndex >= Widgets.GetSize())
			{
				return nullptr;
			}
			Widget& widget = Widgets[uIndex];
			if (!widget.bIsAlive || widget.uGeneration != uGeneration)
			{
				return nullptr;
			}
			return &widget;
		}

		const Widget* FindWidget(LayoutHandle hWidget) const
		{
			uint32 uIndex = 0;
			uint32 uGeneration = 0;
			if (!DecodeHandle(hWidget, uIndex, uGeneration) || uIndex >= Widgets.GetSize())
			{
				return nullptr;
			}
			const Widget& widget = Widgets[uIndex];
			if (!widget.bIsAlive || widget.uGeneration != uGeneration)
			{
				return nullptr;
			}
			return &widget;
		}

		LayoutHandle MakeWidgetHandle(const Widget& widget) const
		{
			// The index is recovered from the slot address; the callers always hold
			// a stable Widgets array while they do this (no growth in between).
			const size_t nIndex = static_cast<size_t>(&widget - Widgets.GetData());
			return MakeHandle(static_cast<uint32>(nIndex), widget.uGeneration);
		}

		// -------- Character pool --------
		bool IsValidTextOffset(uint32 uTextOffset) const
		{
			return uTextOffset < TextPool.GetSize();
		}

		const char* GetTextAtOffset(uint32 uTextOffset) const
		{
			if (!IsValidTextOffset(uTextOffset))
			{
				return nullptr;
			}
			return TextPool.GetData() + uTextOffset;
		}

		// -------- Size resolution --------
		static float ResolveSize(UiSizeMode eMode, float fValue, float fAvailableExtent, float fContentExtent)
		{
			switch (eMode)
			{
			case UiSizeMode::Fixed:
				return SanitizeSize(fValue);
			case UiSizeMode::Percent:
				return SanitizeSize(fValue) * SanitizeSize(fAvailableExtent);
			case UiSizeMode::Auto:
			default:
				return SanitizeSize(fContentExtent);
			}
		}

		// -------- Measure --------
		void MeasureWidget(Widget& widget, float fAvailableWidth, float fAvailableHeight)
		{
			const float fInnerWidth = SanitizeSize(fAvailableWidth - widget.fPaddingLeft - widget.fPaddingRight);
			const float fInnerHeight = SanitizeSize(fAvailableHeight - widget.fPaddingTop - widget.fPaddingBottom);

			float fContentWidth = 0.0f;
			float fContentHeight = 0.0f;

			// A label's intrinsic size is the text it renders.
			if (widget.eType == UiWidgetType::Label && widget.Children.IsEmpty() && widget.uTextLength > 0)
			{
				const char* pText = GetTextAtOffset(widget.uTextOffset);
				Font* pFont = TextSystem::Get().FindFont(widget.uFontHandle);
				if (pText != nullptr && pFont != nullptr)
				{
					float fTextWidth = 0.0f;
					float fTextHeight = 0.0f;
					// The pool stores a NUL after every run, so the offset is also a
					// C string: one copy (String owns its characters) is enough.
					if (pFont->MeasureText(String(pText), fTextWidth, fTextHeight))
					{
						fContentWidth = fTextWidth;
						fContentHeight = fTextHeight;
					}
				}
			}

			// A container's intrinsic size is its children's, stacked according to
			// its direction.
			bool bHasFirstChild = true;
			for (size_t nChildIndex = 0; nChildIndex < widget.Children.GetSize(); ++nChildIndex)
			{
				Widget* pChild = FindWidget(widget.Children[nChildIndex]);
				if (pChild == nullptr || !pChild->bIsVisible)
				{
					continue;
				}

				MeasureWidget(*pChild, fInnerWidth, fInnerHeight);

				const float fGap = bHasFirstChild ? 0.0f : widget.fSpacing;
				switch (widget.eDirection)
				{
				case UiLayoutDirection::Horizontal:
					fContentWidth += fGap + pChild->fMeasuredWidth;
					if (pChild->fMeasuredHeight > fContentHeight)
					{
						fContentHeight = pChild->fMeasuredHeight;
					}
					break;

				case UiLayoutDirection::Overlay:
					if (pChild->fMeasuredWidth > fContentWidth)
					{
						fContentWidth = pChild->fMeasuredWidth;
					}
					if (pChild->fMeasuredHeight > fContentHeight)
					{
						fContentHeight = pChild->fMeasuredHeight;
					}
					break;

				case UiLayoutDirection::Vertical:
				default:
					fContentHeight += fGap + pChild->fMeasuredHeight;
					if (pChild->fMeasuredWidth > fContentWidth)
					{
						fContentWidth = pChild->fMeasuredWidth;
					}
					break;
				}

				bHasFirstChild = false;
			}

			const float fAutoWidth = widget.fPaddingLeft + widget.fPaddingRight + fContentWidth;
			const float fAutoHeight = widget.fPaddingTop + widget.fPaddingBottom + fContentHeight;

			widget.fMeasuredWidth = ResolveSize(widget.eWidthMode, widget.fWidthValue, fAvailableWidth, fAutoWidth);
			widget.fMeasuredHeight = ResolveSize(widget.eHeightMode, widget.fHeightValue, fAvailableHeight, fAutoHeight);
		}

		// -------- Arrange --------
		void ArrangeWidget(Widget& widget, const UiRect& bounds)
		{
			widget.Bounds = bounds;

			const float fInnerX = bounds.fX + widget.fPaddingLeft;
			const float fInnerY = bounds.fY + widget.fPaddingTop;
			const float fInnerWidth = SanitizeSize(bounds.fWidth - widget.fPaddingLeft - widget.fPaddingRight);
			const float fInnerHeight = SanitizeSize(bounds.fHeight - widget.fPaddingTop - widget.fPaddingBottom);

			float fCursorX = fInnerX;
			float fCursorY = fInnerY;
			bool bHasFirstChild = true;

			for (size_t nChildIndex = 0; nChildIndex < widget.Children.GetSize(); ++nChildIndex)
			{
				Widget* pChild = FindWidget(widget.Children[nChildIndex]);
				if (pChild == nullptr || !pChild->bIsVisible)
				{
					continue;
				}

				const float fChildWidth = ResolveSize(pChild->eWidthMode, pChild->fWidthValue, fInnerWidth, pChild->fMeasuredWidth);
				const float fChildHeight = ResolveSize(pChild->eHeightMode, pChild->fHeightValue, fInnerHeight, pChild->fMeasuredHeight);
				const float fGap = bHasFirstChild ? 0.0f : widget.fSpacing;

				UiRect childBounds;
				switch (widget.eDirection)
				{
				case UiLayoutDirection::Horizontal:
					childBounds.fX = fCursorX + fGap;
					childBounds.fY = fInnerY;
					childBounds.fWidth = fChildWidth;
					childBounds.fHeight = fChildHeight;
					fCursorX += fGap + fChildWidth;
					break;

				case UiLayoutDirection::Overlay:
					childBounds.fX = fInnerX;
					childBounds.fY = fInnerY;
					childBounds.fWidth = fChildWidth;
					childBounds.fHeight = fChildHeight;
					break;

				case UiLayoutDirection::Vertical:
				default:
					childBounds.fX = fInnerX;
					childBounds.fY = fCursorY + fGap;
					childBounds.fWidth = fChildWidth;
					childBounds.fHeight = fChildHeight;
					fCursorY += fGap + fChildHeight;
					break;
				}

				ArrangeWidget(*pChild, childBounds);
				bHasFirstChild = false;
			}
		}

		// -------- Destroy --------
		void DetachFromParent(LayoutHandle hWidget)
		{
			Widget* pWidget = FindWidget(hWidget);
			if (pWidget == nullptr)
			{
				return;
			}

			Widget* pParent = FindWidget(pWidget->hParent);
			if (pParent == nullptr)
			{
				return;
			}

			for (size_t nChildIndex = 0; nChildIndex < pParent->Children.GetSize(); ++nChildIndex)
			{
				if (pParent->Children[nChildIndex] == hWidget)
				{
					pParent->Children.RemoveAt(nChildIndex);
					return;
				}
			}
		}

		void DestroyWidgetRecursive(LayoutHandle hWidget)
		{
			Widget* pWidget = FindWidget(hWidget);
			if (pWidget == nullptr)
			{
				return;
			}

			// Copy the child handles first: destroying a child mutates this
			// widget's Children array, which cannot be iterated while it shrinks.
			ArrayList<LayoutHandle> children = pWidget->Children;
			for (size_t nChildIndex = 0; nChildIndex < children.GetSize(); ++nChildIndex)
			{
				DestroyWidgetRecursive(children[nChildIndex]);
			}

			DetachFromParent(hWidget);
			if (hRoot == hWidget)
			{
				hRoot = k_nInvalidLayoutHandle;
			}

			pWidget = FindWidget(hWidget);
			if (pWidget != nullptr)
			{
				pWidget->bIsAlive = false;
				pWidget->Children.Clear();
				++pWidget->uGeneration;
				if (pWidget->uGeneration == 0)
				{
					pWidget->uGeneration = 1;
				}
			}
			bIsLayoutDirty = true;
		}

		// -------- Paint --------
		uint32 AppendWidgetToDrawList(LayoutHandle hWidget, DrawList& outDrawList) const
		{
			const Widget* pWidget = FindWidget(hWidget);
			if (pWidget == nullptr || !pWidget->bIsVisible)
			{
				return 0;
			}

			uint32 uCommandCount = 0;
			if (!pWidget->Bounds.IsEmpty())
			{
				switch (pWidget->eType)
				{
				case UiWidgetType::Panel:
				case UiWidgetType::Button:
					outDrawList.AddRect(pWidget->Bounds, pWidget->Color, pWidget->fCornerRadius);
					++uCommandCount;
					break;

				case UiWidgetType::Image:
					outDrawList.AddTexture(pWidget->Bounds, pWidget->uTextureId, pWidget->Color);
					++uCommandCount;
					break;

				case UiWidgetType::Label:
					if (pWidget->uTextLength > 0)
					{
						const char* pText = GetTextAtOffset(pWidget->uTextOffset);
						if (pText != nullptr)
						{
							UiTextRun textRun;
							textRun.uFontHandle = pWidget->uFontHandle;
							textRun.uTextOffset = pWidget->uTextOffset;
							textRun.uTextLength = pWidget->uTextLength;
							textRun.Rect = pWidget->Bounds;
							textRun.Color = pWidget->Color;
							if (outDrawList.AddTextRun(textRun, pText, pWidget->uTextLength))
							{
								++uCommandCount;
							}
						}
					}
					break;

				default:
					break;
				}
			}

			for (size_t nChildIndex = 0; nChildIndex < pWidget->Children.GetSize(); ++nChildIndex)
			{
				uCommandCount += AppendWidgetToDrawList(pWidget->Children[nChildIndex], outDrawList);
			}
			return uCommandCount;
		}

		// -------- Hit testing --------
		bool HitTestWidget(LayoutHandle hWidget, float fPointX, float fPointY, LayoutHandle& outHandle) const
		{
			const Widget* pWidget = FindWidget(hWidget);
			if (pWidget == nullptr || !pWidget->bIsVisible || !pWidget->Bounds.Contains(fPointX, fPointY))
			{
				return false;
			}

			// Children paint on top of their parent, so they are tested first and
			// in reverse order: the topmost child wins.
			for (size_t nChildIndex = pWidget->Children.GetSize(); nChildIndex > 0; --nChildIndex)
			{
				if (HitTestWidget(pWidget->Children[nChildIndex - 1], fPointX, fPointY, outHandle))
				{
					return true;
				}
			}

			outHandle = hWidget;
			return true;
		}
	};

	// -------------------------------------------------------------------------
	// Construction / lifetime
	// -------------------------------------------------------------------------

	UILayout::UILayout()
	{
		m_pImpl = new (std::nothrow) Impl();
		if (m_pImpl == nullptr)
		{
			LOG_ERROR(kLogTag, "The UI layout state could not be allocated; the layout is unusable.");
			return;
		}

		// The layout's default metrics and limits are configuration, read here
		// once; a missing member is already reported by the native UI settings
		// reader and stays zero, so the failure is visible rather than silently
		// replaced by a built-in value.
		const NativeUiSettings& settings = GetNativeUiSettings();
		Impl& impl = *m_pImpl;
		impl.fDefaultPaddingLeft = settings.fDefaultPaddingLeft;
		impl.fDefaultPaddingTop = settings.fDefaultPaddingTop;
		impl.fDefaultPaddingRight = settings.fDefaultPaddingRight;
		impl.fDefaultPaddingBottom = settings.fDefaultPaddingBottom;
		impl.fDefaultSpacing = settings.fDefaultSpacing;
		impl.eDefaultWidthMode = static_cast<UiSizeMode>(settings.uDefaultWidthMode);
		impl.fDefaultWidthValue = settings.fDefaultWidthValue;
		impl.eDefaultHeightMode = static_cast<UiSizeMode>(settings.uDefaultHeightMode);
		impl.fDefaultHeightValue = settings.fDefaultHeightValue;
		impl.uMaxWidgetCount = settings.uMaxWidgetCount;
		impl.uTextPoolByteSize = settings.uLayoutTextPoolByteCount;
	}

	UILayout::~UILayout()
	{
		delete m_pImpl;
		m_pImpl = nullptr;
	}

	UILayout& UILayout::Get()
	{
		// The registry owns this service: it is created on first use and destroyed
		// explicitly by EngineServices::ShutdownAll().
		return EngineServices::GetService<UILayout>("UILayout");
	}

	// -------------------------------------------------------------------------
	// Character pool
	// -------------------------------------------------------------------------

	uint32 UILayout::AppendText(const char* pTextUtf8, uint32 uTextByteCount)
	{
		if (m_pImpl == nullptr || pTextUtf8 == nullptr || uTextByteCount == 0)
		{
			return k_nInvalidTextOffset;
		}
		Impl& impl = *m_pImpl;

		const size_t nRequiredByteCount = static_cast<size_t>(uTextByteCount) + 1u;
		const size_t nPoolByteCount = static_cast<size_t>(impl.TextPool.GetSize());
		if (nPoolByteCount + nRequiredByteCount > impl.uTextPoolByteSize)
		{
			LOG_ERROR(kLogTag, "AppendText: the character pool reached its {} byte limit.", impl.uTextPoolByteSize);
			return k_nInvalidTextOffset;
		}

		const uint32 uOffset = static_cast<uint32>(nPoolByteCount);
		impl.TextPool.Reserve(nPoolByteCount + nRequiredByteCount);
		for (uint32 uByteIndex = 0; uByteIndex < uTextByteCount; ++uByteIndex)
		{
			impl.TextPool.Add(pTextUtf8[uByteIndex]);
		}
		impl.TextPool.Add('\0');
		return uOffset;
	}

	const char* UILayout::GetTextAtOffset(uint32 uTextOffset) const
	{
		return (m_pImpl != nullptr) ? m_pImpl->GetTextAtOffset(uTextOffset) : nullptr;
	}

	// -------------------------------------------------------------------------
	// Tree
	// -------------------------------------------------------------------------

	LayoutHandle UILayout::CreateWidget(LayoutHandle hParent, UiWidgetType eType)
	{
		if (m_pImpl == nullptr)
		{
			return k_nInvalidLayoutHandle;
		}
		Impl& impl = *m_pImpl;

		if (hParent == k_nInvalidLayoutHandle)
		{
			if (impl.hRoot != k_nInvalidLayoutHandle)
			{
				LOG_ERROR(kLogTag, "CreateWidget: the layout already has a root; pass a parent to add a child.");
				return k_nInvalidLayoutHandle;
			}
		}
		else if (impl.FindWidget(hParent) == nullptr)
		{
			LOG_ERROR(kLogTag, "CreateWidget: the parent handle does not address a live widget.");
			return k_nInvalidLayoutHandle;
		}

		// The widget ceiling is configuration (ui-native.yaml layout.maxWidgetCount):
		// refusing here keeps the tree bounded before a table grows, and reports the
		// one reason the caller can act on.
		uint32 uLiveWidgetCount = 0;
		for (size_t nSlotIndex = 0; nSlotIndex < impl.Widgets.GetSize(); ++nSlotIndex)
		{
			if (impl.Widgets[nSlotIndex].bIsAlive)
			{
				++uLiveWidgetCount;
			}
		}
		if (uLiveWidgetCount >= impl.uMaxWidgetCount)
		{
			LOG_ERROR(kLogTag, "CreateWidget: the configured widget limit ({}) is reached.", impl.uMaxWidgetCount);
			return k_nInvalidLayoutHandle;
		}

		// Reuse a destroyed slot before growing the array.
		uint32 uSlotIndex = UINT32_MAX;
		for (size_t nSlotIndex = 0; nSlotIndex < impl.Widgets.GetSize(); ++nSlotIndex)
		{
			if (!impl.Widgets[nSlotIndex].bIsAlive)
			{
				uSlotIndex = static_cast<uint32>(nSlotIndex);
				break;
			}
		}
		if (uSlotIndex == UINT32_MAX)
		{
			uSlotIndex = static_cast<uint32>(impl.Widgets.GetSize());
			impl.Widgets.Add(Impl::Widget());
		}

		Impl::Widget& widget = impl.Widgets[uSlotIndex];
		const uint32 uGeneration = (widget.uGeneration == 0) ? 1u : (widget.uGeneration + 1u);
		widget = Impl::Widget();
		widget.uGeneration = uGeneration;
		widget.bIsAlive = true;
		widget.eType = eType;
		widget.hParent = hParent;

		// The configured defaults a new widget starts from.
		widget.eWidthMode = impl.eDefaultWidthMode;
		widget.fWidthValue = impl.fDefaultWidthValue;
		widget.eHeightMode = impl.eDefaultHeightMode;
		widget.fHeightValue = impl.fDefaultHeightValue;
		widget.fPaddingLeft = impl.fDefaultPaddingLeft;
		widget.fPaddingTop = impl.fDefaultPaddingTop;
		widget.fPaddingRight = impl.fDefaultPaddingRight;
		widget.fPaddingBottom = impl.fDefaultPaddingBottom;
		widget.fSpacing = impl.fDefaultSpacing;

		const LayoutHandle hWidget = Impl::MakeHandle(uSlotIndex, uGeneration);
		if (hParent == k_nInvalidLayoutHandle)
		{
			impl.hRoot = hWidget;
		}
		else
		{
			Impl::Widget* pParent = impl.FindWidget(hParent);
			if (pParent != nullptr)
			{
				pParent->Children.Add(hWidget);
			}
		}

		impl.bIsLayoutDirty = true;
		return hWidget;
	}

	bool UILayout::DestroyWidget(LayoutHandle hWidget)
	{
		if (m_pImpl == nullptr || m_pImpl->FindWidget(hWidget) == nullptr)
		{
			return false;
		}
		m_pImpl->DestroyWidgetRecursive(hWidget);
		return true;
	}

	void UILayout::Clear()
	{
		if (m_pImpl == nullptr)
		{
			return;
		}
		m_pImpl->Widgets.Clear();
		m_pImpl->PendingUpdates.Clear();
		m_pImpl->TextPool.Clear();
		m_pImpl->hRoot = k_nInvalidLayoutHandle;
		m_pImpl->bIsLayoutDirty = true;
	}

	LayoutHandle UILayout::GetRoot() const
	{
		return (m_pImpl != nullptr) ? m_pImpl->hRoot : k_nInvalidLayoutHandle;
	}

	bool UILayout::IsWidgetValid(LayoutHandle hWidget) const
	{
		return (m_pImpl != nullptr) && (m_pImpl->FindWidget(hWidget) != nullptr);
	}

	UiWidgetType UILayout::GetWidgetType(LayoutHandle hWidget) const
	{
		const Impl::Widget* pWidget = (m_pImpl != nullptr) ? m_pImpl->FindWidget(hWidget) : nullptr;
		return (pWidget != nullptr) ? pWidget->eType : UiWidgetType::Panel;
	}

	uint32 UILayout::GetWidgetCount() const
	{
		if (m_pImpl == nullptr)
		{
			return 0;
		}
		uint32 uWidgetCount = 0;
		for (size_t nSlotIndex = 0; nSlotIndex < m_pImpl->Widgets.GetSize(); ++nSlotIndex)
		{
			if (m_pImpl->Widgets[nSlotIndex].bIsAlive)
			{
				++uWidgetCount;
			}
		}
		return uWidgetCount;
	}

	LayoutHandle UILayout::GetWidgetAt(uint32 uWidgetIndex) const
	{
		if (m_pImpl == nullptr)
		{
			return k_nInvalidLayoutHandle;
		}
		uint32 uLiveIndex = 0;
		for (size_t nSlotIndex = 0; nSlotIndex < m_pImpl->Widgets.GetSize(); ++nSlotIndex)
		{
			const Impl::Widget& widget = m_pImpl->Widgets[nSlotIndex];
			if (!widget.bIsAlive)
			{
				continue;
			}
			if (uLiveIndex == uWidgetIndex)
			{
				return Impl::MakeHandle(static_cast<uint32>(nSlotIndex), widget.uGeneration);
			}
			++uLiveIndex;
		}
		return k_nInvalidLayoutHandle;
	}

	// -------------------------------------------------------------------------
	// Property batch
	// -------------------------------------------------------------------------

	bool UILayout::SetPropertyFloat(LayoutHandle hWidget, UiPropertyId eProperty, float fValue)
	{
		if (m_pImpl == nullptr)
		{
			return false;
		}
		Impl::PendingUpdate update;
		update.hWidget = hWidget;
		update.eProperty = eProperty;
		update.fFloatValue = fValue;
		m_pImpl->PendingUpdates.Add(update);
		return true;
	}

	bool UILayout::SetPropertyInt(LayoutHandle hWidget, UiPropertyId eProperty, int32 nValue)
	{
		if (m_pImpl == nullptr)
		{
			return false;
		}
		Impl::PendingUpdate update;
		update.hWidget = hWidget;
		update.eProperty = eProperty;
		update.uValueA = static_cast<uint32>(nValue);
		m_pImpl->PendingUpdates.Add(update);
		return true;
	}

	bool UILayout::SetPropertyColor(LayoutHandle hWidget, const UiColor& color)
	{
		if (m_pImpl == nullptr)
		{
			return false;
		}
		Impl::PendingUpdate update;
		update.hWidget = hWidget;
		update.eProperty = UiPropertyId::Color;
		update.Color = color;
		m_pImpl->PendingUpdates.Add(update);
		return true;
	}

	bool UILayout::SetPropertyText(LayoutHandle hWidget, uint32 uTextOffset, uint32 uTextLength)
	{
		if (m_pImpl == nullptr)
		{
			return false;
		}
		Impl::PendingUpdate update;
		update.hWidget = hWidget;
		update.eProperty = UiPropertyId::Text;
		update.uValueA = uTextOffset;
		update.uValueB = uTextLength;
		m_pImpl->PendingUpdates.Add(update);
		return true;
	}

	uint32 UILayout::ApplyUpdates()
	{
		if (m_pImpl == nullptr)
		{
			return 0;
		}
		Impl& impl = *m_pImpl;

		uint32 uAppliedUpdateCount = 0;
		for (size_t nUpdateIndex = 0; nUpdateIndex < impl.PendingUpdates.GetSize(); ++nUpdateIndex)
		{
			const Impl::PendingUpdate& update = impl.PendingUpdates[nUpdateIndex];
			Impl::Widget* pWidget = impl.FindWidget(update.hWidget);
			if (pWidget == nullptr)
			{
				// The widget was destroyed after the update was queued; dropping
				// the write is the correct answer.
				continue;
			}

			switch (update.eProperty)
			{
			case UiPropertyId::Visible:
				pWidget->bIsVisible = (update.uValueA != 0);
				break;
			case UiPropertyId::WidthMode:
				pWidget->eWidthMode = static_cast<UiSizeMode>(update.uValueA);
				break;
			case UiPropertyId::WidthValue:
				pWidget->fWidthValue = update.fFloatValue;
				break;
			case UiPropertyId::HeightMode:
				pWidget->eHeightMode = static_cast<UiSizeMode>(update.uValueA);
				break;
			case UiPropertyId::HeightValue:
				pWidget->fHeightValue = update.fFloatValue;
				break;
			case UiPropertyId::PaddingLeft:
				pWidget->fPaddingLeft = update.fFloatValue;
				break;
			case UiPropertyId::PaddingTop:
				pWidget->fPaddingTop = update.fFloatValue;
				break;
			case UiPropertyId::PaddingRight:
				pWidget->fPaddingRight = update.fFloatValue;
				break;
			case UiPropertyId::PaddingBottom:
				pWidget->fPaddingBottom = update.fFloatValue;
				break;
			case UiPropertyId::Spacing:
				pWidget->fSpacing = update.fFloatValue;
				break;
			case UiPropertyId::Direction:
				pWidget->eDirection = static_cast<UiLayoutDirection>(update.uValueA);
				break;
			case UiPropertyId::Color:
				pWidget->Color = update.Color;
				break;
			case UiPropertyId::CornerRadius:
				pWidget->fCornerRadius = update.fFloatValue;
				break;
			case UiPropertyId::FontHandle:
				pWidget->uFontHandle = update.uValueA;
				break;
			case UiPropertyId::TextureId:
				pWidget->uTextureId = update.uValueA;
				break;
			case UiPropertyId::Text:
				pWidget->uTextOffset = update.uValueA;
				pWidget->uTextLength = update.uValueB;
				break;
			default:
				continue;
			}
			++uAppliedUpdateCount;
		}

		impl.PendingUpdates.Clear();
		if (uAppliedUpdateCount > 0)
		{
			impl.bIsLayoutDirty = true;
		}
		return uAppliedUpdateCount;
	}

	bool UILayout::HasPendingUpdates() const
	{
		return (m_pImpl != nullptr) && !m_pImpl->PendingUpdates.IsEmpty();
	}

	uint32 UILayout::GetPendingUpdateCount() const
	{
		return (m_pImpl != nullptr) ? static_cast<uint32>(m_pImpl->PendingUpdates.GetSize()) : 0;
	}

	// -------------------------------------------------------------------------
	// Measure / arrange
	// -------------------------------------------------------------------------

	void UILayout::Measure(float fAvailableWidth, float fAvailableHeight)
	{
		if (m_pImpl == nullptr)
		{
			return;
		}
		Impl::Widget* pRoot = m_pImpl->FindWidget(m_pImpl->hRoot);
		if (pRoot == nullptr)
		{
			return;
		}
		m_pImpl->MeasureWidget(*pRoot, fAvailableWidth, fAvailableHeight);
	}

	void UILayout::Arrange(const UiRect& frameRect)
	{
		if (m_pImpl == nullptr)
		{
			return;
		}
		Impl::Widget* pRoot = m_pImpl->FindWidget(m_pImpl->hRoot);
		if (pRoot == nullptr)
		{
			return;
		}

		// The root takes the frame's extent (a fixed/percent root size is still
		// honoured on the way down to its children, but the frame is what it
		// paints into).
		m_pImpl->ArrangeWidget(*pRoot, frameRect);
		m_pImpl->bIsLayoutDirty = false;
	}

	void UILayout::Layout(float fWidth, float fHeight)
	{
		ApplyUpdates();

		UiRect frameRect;
		frameRect.fX = 0.0f;
		frameRect.fY = 0.0f;
		frameRect.fWidth = SanitizeSize(fWidth);
		frameRect.fHeight = SanitizeSize(fHeight);
		Measure(frameRect.fWidth, frameRect.fHeight);
		Arrange(frameRect);
	}

	bool UILayout::GetBounds(LayoutHandle hWidget, UiRect& outBounds) const
	{
		const Impl::Widget* pWidget = (m_pImpl != nullptr) ? m_pImpl->FindWidget(hWidget) : nullptr;
		if (pWidget == nullptr)
		{
			outBounds = UiRect();
			return false;
		}
		outBounds = pWidget->Bounds;
		return true;
	}

	LayoutHandle UILayout::HitTest(float fPointX, float fPointY) const
	{
		if (m_pImpl == nullptr)
		{
			return k_nInvalidLayoutHandle;
		}
		LayoutHandle hHitWidget = k_nInvalidLayoutHandle;
		if (m_pImpl->HitTestWidget(m_pImpl->hRoot, fPointX, fPointY, hHitWidget))
		{
			return hHitWidget;
		}
		return k_nInvalidLayoutHandle;
	}

	uint32 UILayout::AppendToDrawList(DrawList& outDrawList) const
	{
		if (m_pImpl == nullptr)
		{
			return 0;
		}
		return m_pImpl->AppendWidgetToDrawList(m_pImpl->hRoot, outDrawList);
	}
}
