#pragma once

#include "Core/Core.h"
#include "Core/EngineSettings.h"
#include "Core/String/String.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// SubsystemConfig
	// -------------------------------------------------------------------------
	// THE ONE READ of the renderer and UI subsystem documents (M-13, GAP-32).
	//
	// Before this module, render.yaml was opened by five different constructors
	// and ui-native.yaml by a UI singleton, each answering a missing limit with
	// 0/false - a renderer that silently recorded no commands, a UI that could
	// not draw. Now the host calls LoadAndValidateSubsystemConfigs() ONCE during
	// EngineHost_Initialize, before any renderer or UI service exists:
	//
	//   * render.yaml, ui.yaml and ui-native.yaml are loaded once (through the
	//     SAME Core/Config cache every other reader uses) and every key those
	//     documents are required to carry is checked - not a subset;
	//   * a missing key, a zero LIMIT or an inconsistent limit range does not
	//     fail one subsystem at a time: the whole list comes back in ONE report
	//     string, each entry formatted "<file>:<dotted.key>", so the host can
	//     refuse to run and name everything that is wrong at once;
	//   * on success the parsed values are stored in the typed POD structs
	//     Vsp::RenderLimits / Vsp::UiLimits / Vsp::SubsystemConfig, which live in
	//     Core/EngineSettings.h because every consumer links Core while the RHI
	//     and VulkanRHI modules cannot depend on Resource (Resource depends on
	//     RHI). The constructors read EngineSettings::Get().Subsystem instead of
	//     opening Config themselves, so a complete document is validated once and
	//     a missing one can never become a zero limit.
	//
	// ui.yaml has no native typed copy on purpose: its theme/text/widget values
	// are consumed by managed code through the configuration ABI (Engine.Managed
	// .UI -> VspConfig_*). The validator still checks every key it must carry, so
	// a deployment cannot start with a ui.yaml that would paint zeros.
	//
	// PRECONDITION: VspPaths::Initialize() must have succeeded - the documents are
	// located through VspPaths::ResolveResourceDirectory(), not through a
	// process-wide Config directory (the validator must not depend on the order
	// the host happens to set that). The function loads by explicit path.
	//
	// LOGGING: this function logs NOTHING. The single report is the caller's to
	// log/print exactly once, which is what keeps a broken deployment to one line.
	//
	// Nothing throws; the failure channel is the return value plus the report.
	// -------------------------------------------------------------------------
	RUNTIME_API bool LoadAndValidateSubsystemConfigs(String& outMissingKeysReport);
}
