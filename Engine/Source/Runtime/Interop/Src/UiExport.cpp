#include "Core/RuntimePCH.h"

#include <cstddef>
#include <cstring>

#include "Core/Diagnostics/ErrorHandling.h"
#include "Interop/InteropExport.h"
#include "UI/DrawList.h"
#include "UI/UiFrame.h"
#include "UI/UILayout.h"
#include "UI/WidgetCommand.h"

// -------------------------------------------------------------------------
// Native-UI exports consumed by managed code (C# -> C++ direction).
//
// The managed UI builds one frame per engine frame:
//
//   VspUI_BeginFrame(w, h)                       - opens the frame
//   VspLayout_*                                  - edits the retained tree
//   VspUI_Push*                                  - immediate-mode commands
//   VspUI_PushPointerEvent(...)                  - raw pointer samples
//   VspUI_SubmitFrame()                          - layout + draw list + events
//   VspUI_GetDrawList()                          - read back the draw list
//   VspUI_PopEvent(&event)                       - read back routed events
//
// STRINGS NEVER CROSS AS OBJECTS. The layout owns a UTF-8 CHARACTER POOL:
// VspLayout_AppendText copies bytes and returns an offset, and a text property
// is that offset + a length (VspLayout_SetPropertyText). The draw list owns an
// equivalent pool: a returned command's text is (uTextOffset, uTextLength) into
// VspUIDrawList::pTextPool, NUL-terminated. Nothing here uses std::string,
// throws, or allocates a managed object.
//
// Every export validates the handles/buffers it is given and answers with the
// empty value after the engine log recorded why; an invalid handle is never a
// crash.
// -------------------------------------------------------------------------

static constexpr const char* kLogTag = "UiExports";

// -------------------------------------------------------------------------
// C ABI mirrors of the native POD
// -------------------------------------------------------------------------
// The managed side P/Invokes these functions and blits the command array: the
// mirror below is the exact memory layout of Vsp::UiDrawCommand, checked at
// compile time so a change to the native struct fails THIS file instead of
// silently breaking managed code.
// -------------------------------------------------------------------------
struct VspUIDrawCommand
{
	uint32 eType;
	uint32 uAuxiliary;
	float fRectXywh[4];
	float fColorRgba[4];
	uint32 uTextOffset;
	uint32 uTextLength;
	float fCornerRadius;
	float fTexCoordUvUv[4];
};

struct VspUIDrawList
{
	// VspUIDrawCommand array; valid until the next VspUI_BeginFrame.
	const VspUIDrawCommand* pCommands;
	uint32 uCommandCount;
	uint32 uClipDepth;

	// The UTF-8 pool the commands' uTextOffset/uTextLength address. Every run is
	// NUL-terminated, so (pTextPool + uTextOffset) is also a C string.
	const char* pTextPool;
	uint32 uTextPoolByteCount;
	uint32 uReserved;
};

struct VspUIEvent
{
	uint32 eType;      // Vsp::UiEventType
	uint32 uButton;
	uint64 hWidget;    // Vsp::LayoutHandle (0 = none)
	float fX;
	float fY;
};

static_assert(sizeof(VspUIDrawCommand) == sizeof(Vsp::UiDrawCommand),
	"The C ABI draw command must match Vsp::UiDrawCommand byte for byte.");
static_assert(offsetof(VspUIDrawCommand, fRectXywh) == offsetof(Vsp::UiDrawCommand, Rect),
	"VspUIDrawCommand::fRectXywh must mirror Vsp::UiDrawCommand::Rect.");
static_assert(offsetof(VspUIDrawCommand, fColorRgba) == offsetof(Vsp::UiDrawCommand, Color),
	"VspUIDrawCommand::fColorRgba must mirror Vsp::UiDrawCommand::Color.");
static_assert(offsetof(VspUIDrawCommand, uTextOffset) == offsetof(Vsp::UiDrawCommand, uTextOffset),
	"VspUIDrawCommand::uTextOffset must mirror Vsp::UiDrawCommand::uTextOffset.");
static_assert(offsetof(VspUIDrawCommand, fTexCoordUvUv) == offsetof(Vsp::UiDrawCommand, fTexCoordU0),
	"VspUIDrawCommand::fTexCoordUvUv must mirror Vsp::UiDrawCommand's texture coordinates.");
static_assert(sizeof(VspUIEvent) == 24,
	"VspUIEvent is blitted by managed code; its layout must stay 24 bytes.");

// The POD view VspUI_GetDrawList hands out. Rebuilt on every call from the
// frame's draw list, so it never outlives the state it describes.
static VspUIDrawList g_UiDrawListView = {};

// -------------------------------------------------------------------------
// Retained layout
// -------------------------------------------------------------------------

CSHARP_EXPORT uint64 VspLayout_Create(uint64 uParentHandle, uint32 uWidgetType)
{
	return Vsp::UILayout::Get().CreateWidget(
		static_cast<Vsp::LayoutHandle>(uParentHandle),
		static_cast<Vsp::UiWidgetType>(uWidgetType));
}

CSHARP_EXPORT int32 VspLayout_Destroy(uint64 uHandle)
{
	return Vsp::UILayout::Get().DestroyWidget(static_cast<Vsp::LayoutHandle>(uHandle)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspLayout_IsValid(uint64 uHandle)
{
	return Vsp::UILayout::Get().IsWidgetValid(static_cast<Vsp::LayoutHandle>(uHandle)) ? 1 : 0;
}

CSHARP_EXPORT uint64 VspLayout_GetRoot()
{
	return static_cast<uint64>(Vsp::UILayout::Get().GetRoot());
}

CSHARP_EXPORT int32 VspLayout_GetWidgetCount()
{
	return static_cast<int32>(Vsp::UILayout::Get().GetWidgetCount());
}

CSHARP_EXPORT uint64 VspLayout_GetWidgetAt(int32 nWidgetIndex)
{
	if (nWidgetIndex < 0)
	{
		return 0;
	}
	return static_cast<uint64>(Vsp::UILayout::Get().GetWidgetAt(static_cast<uint32>(nWidgetIndex)));
}

CSHARP_EXPORT void VspLayout_Clear()
{
	Vsp::UILayout::Get().Clear();
}

// Copies UTF-8 bytes into the layout's character pool and returns the offset
// (-1 on failure). The offset is what VspLayout_SetPropertyText stores.
CSHARP_EXPORT int32 VspLayout_AppendText(const uint8* pTextUtf8, int32 nByteCount)
{
	if (pTextUtf8 == nullptr || nByteCount <= 0)
	{
		VSP_RETURN_EMPTY(-1, kLogTag, "VspLayout_AppendText was given an empty string.");
	}

	const uint32 uTextOffset = Vsp::UILayout::Get().AppendText(
		reinterpret_cast<const char*>(pTextUtf8), static_cast<uint32>(nByteCount));
	if (uTextOffset == Vsp::UILayout::k_nInvalidTextOffset)
	{
		return -1;
	}
	return static_cast<int32>(uTextOffset);
}

CSHARP_EXPORT int32 VspLayout_SetPropertyFloat(uint64 uHandle, uint32 uPropertyId, float fValue)
{
	return Vsp::UILayout::Get().SetPropertyFloat(
		static_cast<Vsp::LayoutHandle>(uHandle),
		static_cast<Vsp::UiPropertyId>(uPropertyId),
		fValue) ? 1 : 0;
}

CSHARP_EXPORT int32 VspLayout_SetPropertyInt(uint64 uHandle, uint32 uPropertyId, int32 nValue)
{
	return Vsp::UILayout::Get().SetPropertyInt(
		static_cast<Vsp::LayoutHandle>(uHandle),
		static_cast<Vsp::UiPropertyId>(uPropertyId),
		nValue) ? 1 : 0;
}

CSHARP_EXPORT int32 VspLayout_SetPropertyColor(uint64 uHandle, float fRed, float fGreen, float fBlue, float fAlpha)
{
	Vsp::UiColor color;
	color.fRed = fRed;
	color.fGreen = fGreen;
	color.fBlue = fBlue;
	color.fAlpha = fAlpha;
	return Vsp::UILayout::Get().SetPropertyColor(
		static_cast<Vsp::LayoutHandle>(uHandle), color) ? 1 : 0;
}

CSHARP_EXPORT int32 VspLayout_SetPropertyText(uint64 uHandle, uint32 uTextOffset, uint32 uTextLength)
{
	return Vsp::UILayout::Get().SetPropertyText(
		static_cast<Vsp::LayoutHandle>(uHandle), uTextOffset, uTextLength) ? 1 : 0;
}

// One generic setter for the properties whose value is a single number: the
// int-valued properties read nValue, the float-valued ones read fValue. Color
// and Text carry more than one value, so they keep their typed entry points
// (VspLayout_SetPropertyColor / VspLayout_SetPropertyText).
CSHARP_EXPORT int32 VspLayout_SetProperty(uint64 uHandle, uint32 uPropertyId, float fValue, int32 nValue)
{
	const Vsp::UiPropertyId eProperty = static_cast<Vsp::UiPropertyId>(uPropertyId);
	switch (eProperty)
	{
	case Vsp::UiPropertyId::Visible:
	case Vsp::UiPropertyId::WidthMode:
	case Vsp::UiPropertyId::HeightMode:
	case Vsp::UiPropertyId::Direction:
	case Vsp::UiPropertyId::FontHandle:
	case Vsp::UiPropertyId::TextureId:
		return Vsp::UILayout::Get().SetPropertyInt(
			static_cast<Vsp::LayoutHandle>(uHandle), eProperty, nValue) ? 1 : 0;

	case Vsp::UiPropertyId::WidthValue:
	case Vsp::UiPropertyId::HeightValue:
	case Vsp::UiPropertyId::PaddingLeft:
	case Vsp::UiPropertyId::PaddingTop:
	case Vsp::UiPropertyId::PaddingRight:
	case Vsp::UiPropertyId::PaddingBottom:
	case Vsp::UiPropertyId::Spacing:
	case Vsp::UiPropertyId::CornerRadius:
		return Vsp::UILayout::Get().SetPropertyFloat(
			static_cast<Vsp::LayoutHandle>(uHandle), eProperty, fValue) ? 1 : 0;

	case Vsp::UiPropertyId::Color:
	case Vsp::UiPropertyId::Text:
	default:
		VSP_RETURN_EMPTY(0, kLogTag,
			"VspLayout_SetProperty: property {} carries more than one value; use its typed setter.",
			uPropertyId);
	}
}

CSHARP_EXPORT int32 VspLayout_ApplyUpdates()
{
	return static_cast<int32>(Vsp::UILayout::Get().ApplyUpdates());
}

CSHARP_EXPORT int32 VspLayout_Layout(float fWidth, float fHeight)
{
	Vsp::UILayout::Get().Layout(fWidth, fHeight);
	return 1;
}

CSHARP_EXPORT int32 VspLayout_GetBounds(uint64 uHandle, float* pOutXywh)
{
	if (pOutXywh == nullptr)
	{
		VSP_RETURN_EMPTY(0, kLogTag, "VspLayout_GetBounds was given a null output buffer.");
	}

	Vsp::UiRect bounds;
	if (!Vsp::UILayout::Get().GetBounds(static_cast<Vsp::LayoutHandle>(uHandle), bounds))
	{
		pOutXywh[0] = 0.0f;
		pOutXywh[1] = 0.0f;
		pOutXywh[2] = 0.0f;
		pOutXywh[3] = 0.0f;
		return 0;
	}

	pOutXywh[0] = bounds.fX;
	pOutXywh[1] = bounds.fY;
	pOutXywh[2] = bounds.fWidth;
	pOutXywh[3] = bounds.fHeight;
	return 1;
}

CSHARP_EXPORT int32 VspLayout_HitTest(float fPointX, float fPointY, uint64* pOutHandle)
{
	if (pOutHandle == nullptr)
	{
		VSP_RETURN_EMPTY(0, kLogTag, "VspLayout_HitTest was given a null output handle.");
	}

	const Vsp::LayoutHandle hHitWidget = Vsp::UILayout::Get().HitTest(fPointX, fPointY);
	*pOutHandle = static_cast<uint64>(hHitWidget);
	return (hHitWidget != Vsp::k_nInvalidLayoutHandle) ? 1 : 0;
}

// -------------------------------------------------------------------------
// Frame + immediate-mode commands
// -------------------------------------------------------------------------

CSHARP_EXPORT int32 VspUI_BeginFrame(float fWidth, float fHeight)
{
	return Vsp::UiFrame::Get().BeginFrame(fWidth, fHeight) ? 1 : 0;
}

CSHARP_EXPORT int32 VspUI_SubmitFrame()
{
	return Vsp::UiFrame::Get().SubmitFrame() ? 1 : 0;
}

CSHARP_EXPORT void VspUI_PushRect(
	float fX, float fY, float fWidth, float fHeight,
	float fRed, float fGreen, float fBlue, float fAlpha,
	float fCornerRadius)
{
	Vsp::UiRect rect;
	rect.fX = fX;
	rect.fY = fY;
	rect.fWidth = fWidth;
	rect.fHeight = fHeight;

	Vsp::UiColor color;
	color.fRed = fRed;
	color.fGreen = fGreen;
	color.fBlue = fBlue;
	color.fAlpha = fAlpha;

	Vsp::UiFrame::Get().GetCommandBuffer().PushRect(rect, color, fCornerRadius);
}

CSHARP_EXPORT int32 VspUI_PushText(
	uint32 uFontHandle,
	float fX, float fY, float fWidth, float fHeight,
	float fRed, float fGreen, float fBlue, float fAlpha,
	const uint8* pTextUtf8,
	int32 nByteCount)
{
	if (pTextUtf8 == nullptr || nByteCount <= 0)
	{
		VSP_RETURN_EMPTY(0, kLogTag, "VspUI_PushText was given an empty string.");
	}

	Vsp::UiRect rect;
	rect.fX = fX;
	rect.fY = fY;
	rect.fWidth = fWidth;
	rect.fHeight = fHeight;

	Vsp::UiColor color;
	color.fRed = fRed;
	color.fGreen = fGreen;
	color.fBlue = fBlue;
	color.fAlpha = fAlpha;

	return Vsp::UiFrame::Get().GetCommandBuffer().PushText(
		uFontHandle, rect, color,
		reinterpret_cast<const char*>(pTextUtf8), static_cast<uint32>(nByteCount)) ? 1 : 0;
}

CSHARP_EXPORT void VspUI_PushTexture(
	uint32 uTextureId,
	float fX, float fY, float fWidth, float fHeight,
	float fRed, float fGreen, float fBlue, float fAlpha,
	float fTexCoordU0, float fTexCoordV0, float fTexCoordU1, float fTexCoordV1)
{
	Vsp::UiRect rect;
	rect.fX = fX;
	rect.fY = fY;
	rect.fWidth = fWidth;
	rect.fHeight = fHeight;

	Vsp::UiColor color;
	color.fRed = fRed;
	color.fGreen = fGreen;
	color.fBlue = fBlue;
	color.fAlpha = fAlpha;

	Vsp::UiFrame::Get().GetCommandBuffer().PushTexture(
		uTextureId, rect, color, fTexCoordU0, fTexCoordV0, fTexCoordU1, fTexCoordV1);
}

CSHARP_EXPORT void VspUI_PushClipRect(float fX, float fY, float fWidth, float fHeight)
{
	Vsp::UiRect rect;
	rect.fX = fX;
	rect.fY = fY;
	rect.fWidth = fWidth;
	rect.fHeight = fHeight;
	Vsp::UiFrame::Get().GetCommandBuffer().PushClipRect(rect);
}

CSHARP_EXPORT void VspUI_PopClipRect()
{
	Vsp::UiFrame::Get().GetCommandBuffer().PopClipRect();
}

// The draw list of the last submitted frame. The returned pointer and the arrays
// it names are owned by the engine and stay valid until the next
// VspUI_BeginFrame; managed code must copy what it keeps.
CSHARP_EXPORT const VspUIDrawList* VspUI_GetDrawList()
{
	const Vsp::DrawList& drawList = Vsp::UiFrame::Get().GetDrawList();

	g_UiDrawListView.pCommands = reinterpret_cast<const VspUIDrawCommand*>(drawList.GetCommands().GetData());
	g_UiDrawListView.uCommandCount = drawList.GetCommandCount();
	g_UiDrawListView.uClipDepth = drawList.GetClipDepth();
	g_UiDrawListView.pTextPool = drawList.GetTextPool().GetData();
	g_UiDrawListView.uTextPoolByteCount = drawList.GetTextPoolByteCount();
	g_UiDrawListView.uReserved = 0;
	return &g_UiDrawListView;
}

// -------------------------------------------------------------------------
// Input events
// -------------------------------------------------------------------------

CSHARP_EXPORT int32 VspUI_PushPointerEvent(uint32 uEventType, float fX, float fY, uint32 uButton)
{
	return Vsp::UiFrame::Get().PushPointerEvent(
		static_cast<Vsp::UiPointerEventType>(uEventType), fX, fY, uButton) ? 1 : 0;
}

// Pops the oldest routed event. Returns 1 when pOutEvent was written, 0 when no
// event is queued (the output is zeroed either way).
CSHARP_EXPORT int32 VspUI_PopEvent(VspUIEvent* pOutEvent)
{
	if (pOutEvent == nullptr)
	{
		VSP_RETURN_EMPTY(0, kLogTag, "VspUI_PopEvent was given a null output event.");
	}

	Vsp::UiEvent uiEvent;
	if (!Vsp::UiFrame::Get().PopEvent(uiEvent))
	{
		pOutEvent->eType = 0;
		pOutEvent->uButton = 0;
		pOutEvent->hWidget = 0;
		pOutEvent->fX = 0.0f;
		pOutEvent->fY = 0.0f;
		return 0;
	}

	pOutEvent->eType = static_cast<uint32>(uiEvent.eType);
	pOutEvent->uButton = uiEvent.uButton;
	pOutEvent->hWidget = static_cast<uint64>(uiEvent.hWidget);
	pOutEvent->fX = uiEvent.fX;
	pOutEvent->fY = uiEvent.fY;
	return 1;
}

CSHARP_EXPORT int32 VspUI_GetPendingEventCount()
{
	return static_cast<int32>(Vsp::UiFrame::Get().GetPendingEventCount());
}

CSHARP_EXPORT uint64 VspUI_GetHoveredWidget()
{
	return static_cast<uint64>(Vsp::UiFrame::Get().GetHoveredWidget());
}

CSHARP_EXPORT uint64 VspUI_GetPressedWidget()
{
	return static_cast<uint64>(Vsp::UiFrame::Get().GetPressedWidget());
}

CSHARP_EXPORT void VspUI_SetBuildLayoutDrawList(int32 bIsEnabled)
{
	Vsp::UiFrame::Get().SetBuildLayoutDrawList(bIsEnabled != 0);
}

CSHARP_EXPORT int32 VspUI_GetDrawListCommandCount()
{
	return static_cast<int32>(Vsp::UiFrame::Get().GetDrawList().GetCommandCount());
}
