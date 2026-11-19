#pragma once

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// NativeUiSettings
	// -------------------------------------------------------------------------
	// The native UI's metrics and limits, read from Resource/ui-native.yaml
	// through Core/Config. This header is INTERNAL to the UI module: the values
	// below are the UI implementation's own policy, so no other module compiles
	// against them (Render/UIRenderer reads its image limits from render.yaml).
	//
	// The defaults of every member are ZERO on purpose: a missing member is
	// answered with 0 by Config and stays 0 here, so a deployment that forgot a
	// metric sees the failure in the log instead of silently running with a
	// built-in number the file never named.
	// -------------------------------------------------------------------------
	struct NativeUiSettings
	{
		// -------- layout --------
		float fDefaultPaddingLeft = 0.0f;
		float fDefaultPaddingTop = 0.0f;
		float fDefaultPaddingRight = 0.0f;
		float fDefaultPaddingBottom = 0.0f;
		float fDefaultSpacing = 0.0f;
		uint32 uDefaultWidthMode = 0;
		float fDefaultWidthValue = 0.0f;
		uint32 uDefaultHeightMode = 0;
		float fDefaultHeightValue = 0.0f;
		uint32 uMaxWidgetCount = 0;
		uint32 uLayoutTextPoolByteCount = 0;

		// -------- draw list --------
		uint32 uDrawListMaxCommandCount = 0;
		uint32 uDrawListTextPoolByteCount = 0;

		// -------- immediate-mode command buffer --------
		uint32 uWidgetCommandMaxCommandCount = 0;
		uint32 uWidgetCommandTextPoolByteCount = 0;

		// -------- frame event queues --------
		uint32 uMaxQueuedPointerEventCount = 0;
		uint32 uMaxQueuedEventCount = 0;

		// -------- font --------
		// The coverage atlas is one square RGBA8 texture; the pixel sizes below
		// are the range a caller may ask a face to be prepared at.
		uint32 uFontAtlasSize = 0;
		float fFontMinimumPixelSize = 0.0f;
		float fFontMaximumPixelSize = 0.0f;

		// True once the file was found and parsed; false means Config logged the
		// reason and every metric above is unset.
		bool bIsLoaded = false;
	};

	// The process-wide UI metrics (read once, on first use, from ui-native.yaml).
	const NativeUiSettings& GetNativeUiSettings();
}
