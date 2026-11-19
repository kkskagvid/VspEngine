# ---------------------------------------------------------------------------
# ScriptBackend - the intermediate layer between the C++ engine core and the
# managed (C#) runtime.
#
# It is the ONLY library in the project that depends on VspDotnetHost, and
# VspInterop/EngineHost depend on IT instead of on the host. The dependency runs
# one way: engine modules -> VspScriptBackend -> VspDotnetHost. Nothing in the
# engine can reach a hosting type by accident, because the hosting module is
# not on its include path unless it asks for the backend.
# ---------------------------------------------------------------------------
vsp_add_module(VspScriptBackend "${CMAKE_CURRENT_SOURCE_DIR}"
    DEPENDS VspCore VspDotnetHost)
