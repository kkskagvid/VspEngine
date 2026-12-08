#pragma once

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// NativeUiSettings
	// -------------------------------------------------------------------------
	// The native UI's metrics and limits. This header is INTERNAL to the UI
	// module: the values below are the UI implementation's own policy, so no
	// other module compiles against them (Render/UIRenderer reads its image
	// limits from render.yaml).
	//
	// They are the typed view of Resource/ui-native.yaml, which the host validates
	// ONCE at startup (Resource/SubsystemConfig.cpp) and stores in
	// EngineSettings::Subsystem.Ui - the UI never opens the document itself. The
	// defaults of every member are ZERO on purpose: a consumer without a
	// successful validation keeps zeros and bIsLoaded false, so a broken
	// deployment reports rather than silently running on built-in numbers.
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

	// The process-wide UI metrics (copied once, on first use, from the validated
	// typed view of ui-native.yaml; the document itself is not opened here).
	const NativeUiSettings& GetNativeUiSettings();
}
