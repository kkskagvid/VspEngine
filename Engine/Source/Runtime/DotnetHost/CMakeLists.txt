# ---------------------------------------------------------------------------
# COMPATIBILITY ENTRY POINT - the pre-refactor directory name.
#
# The hosting implementation moved to Engine/Source/Runtime/Host/Dotnet (module
# VspDotnetHost) and the intermediate layer now lives in
# Engine/Source/Runtime/ScriptBackend (module VspScriptBackend). The top-level
# CMakeLists still names this directory, so this file forwards to the real
# module directories instead of owning sources of its own; the directory exists
# only so the top-level file does not have to change.
#
# ORDER MATTERS: VspScriptBackend delegates to VspDotnetHost, and the top-level
# project adds this directory BEFORE Interop and EngineHost, so both targets
# exist by the time anything links them.
# ---------------------------------------------------------------------------
add_subdirectory("${CMAKE_CURRENT_SOURCE_DIR}/../Host/Dotnet" "${CMAKE_CURRENT_BINARY_DIR}/HostDotnet")
add_subdirectory("${CMAKE_CURRENT_SOURCE_DIR}/../ScriptBackend" "${CMAKE_CURRENT_BINARY_DIR}/ScriptBackend")
