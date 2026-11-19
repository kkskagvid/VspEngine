# ---------------------------------------------------------------------------
# COMPATIBILITY ENTRY POINT - the pre-refactor directory name.
#
# The EngineHost implementation (the one dynamic library of the project) moved
# to Engine/Source/Runtime/Host/Engine. The top-level CMakeLists still names
# this directory, so this file forwards to the real module directory; the
# directory exists only so the top-level file does not have to change.
# ---------------------------------------------------------------------------
add_subdirectory("${CMAKE_CURRENT_SOURCE_DIR}/../Host/Engine" "${CMAKE_CURRENT_BINARY_DIR}/HostEngine")
