# ---------------------------------------------------------------------------
# EngineHost.dll - THE ONLY dynamic library of the project.
#
# It is an aggregation layer: it links every runtime static library, owns the
# lifecycle of the subsystems and exposes the EngineHost_* C ABI. Nothing else
# in the project is a DLL, so there is exactly one copy of Core and one copy of
# every global (logging backends, allocators, service registry).
# ---------------------------------------------------------------------------
file(GLOB_RECURSE ENGINEHOST_SOURCES CONFIGURE_DEPENDS
    "${CMAKE_CURRENT_SOURCE_DIR}/Src/*.cpp")

add_library(EngineHost SHARED ${ENGINEHOST_SOURCES})

target_include_directories(EngineHost
    PUBLIC "${CMAKE_CURRENT_SOURCE_DIR}/Public"
    PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/Internal")

target_compile_features(EngineHost PRIVATE cxx_std_20)
target_compile_options(EngineHost PRIVATE
    $<$<CXX_COMPILER_ID:MSVC>:/utf-8>
    $<$<CXX_COMPILER_ID:MSVC>:/permissive->
    $<$<CXX_COMPILER_ID:MSVC>:/W3>
    $<$<CXX_COMPILER_ID:MSVC>:/EHsc>
    $<$<CXX_COMPILER_ID:MSVC>:/MP>)
target_compile_definitions(EngineHost PRIVATE ENGINE_HOST_EXPORTS)
target_link_options(EngineHost PRIVATE
    "$<$<CXX_COMPILER_ID:MSVC>:/MAP:${ENGINE_RUN_DIR}/EngineHost.map>")

target_link_libraries(EngineHost PRIVATE
    VspInterop VspDotnetHost VspRender VspPhysics VspResource VspWorld
    VspUI VspVulkanRHI VspRHI VspPlatforms VspCore
    VspTpICU VspTpFreeType VspTpVulkan VspTpGlm
    user32 gdi32 shell32 ole32 advapi32 dbghelp)

set_target_properties(EngineHost PROPERTIES
    FOLDER "Runtime"
    OUTPUT_NAME "EngineHost")

# The Interop module is a static library of C ABI export translation units.
# Nothing inside EngineHost references them, so the linker would drop them
# from the image - whole-archive keeps every Vsp*_* export in the DLL, which is
# what the managed P/Invoke layer binds to.
target_link_options(EngineHost PRIVATE
    "$<$<CXX_COMPILER_ID:MSVC>:/WHOLEARCHIVE:$<TARGET_FILE:VspInterop>>")

# Stage everything a run reads from disk (resources, compiled shaders and the
# game project's content directory) next to the DLL. The script is tolerant of
# content that has not been produced yet.
add_custom_command(TARGET EngineHost POST_BUILD
    COMMAND ${CMAKE_COMMAND}
        -DENGINE_RUN_DIR="${ENGINE_RUN_DIR}"
        -DENGINE_SOURCE_DIR="${CMAKE_CURRENT_SOURCE_DIR}/../../../.."
        -DCONFIG="$<CONFIG>"
        -P "${CMAKE_CURRENT_SOURCE_DIR}/../../../../CMake/StageRuntime.cmake"
    VERBATIM)