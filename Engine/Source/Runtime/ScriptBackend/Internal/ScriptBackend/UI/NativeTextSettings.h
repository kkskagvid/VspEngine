#pragma once

#include "Core/Core.h"

namespace Vsp
{
	struct NativeTextSettings
	{
		uint32 uFontAtlasSize = 1024;
		float fFontMinimumPixelSize = 4.0f;
		float fFontMaximumPixelSize = 256.0f;
	};

	const NativeTextSettings& GetNativeTextSettings();
}
