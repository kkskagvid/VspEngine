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
    VspInterop VspScriptBackend VspRender VspPhysics VspResource VspWorld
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

# Stage everything a run reads from disk (resources, configuration files,
# compiled shaders and the game project's content directory) next to the DLL.
# The command produces a STAMP file: staging runs when the stamp is missing or
# one of the configuration/content inputs is newer, so a changed YAML document
# reaches the run directory without a manual copy (and without depending on the
# DLL having been relinked).
# Five levels up: Engine/Source/Runtime/Host/Engine -> the repository root.
set(STAGE_CONFIG_INPUTS
    "${CMAKE_CURRENT_SOURCE_DIR}/../../../../../Engine/Resources/Config/VspPaths.yaml"
    "${CMAKE_CURRENT_SOURCE_DIR}/../../../../../Engine/Resources/Resource/engine.yaml"
    "${CMAKE_CURRENT_SOURCE_DIR}/../../../../../Engine/Resources/Resource/launch.yaml"
    "${CMAKE_CURRENT_SOURCE_DIR}/../../../../../Engine/Resources/Resource/render.yaml"
    "${CMAKE_CURRENT_SOURCE_DIR}/../../../../../Engine/Resources/Resource/ui-native.yaml"
    "${CMAKE_CURRENT_SOURCE_DIR}/../../../../../Engine/Resources/Resource/ui.yaml"
    "${CMAKE_CURRENT_SOURCE_DIR}/../../../../../Engine/Resources/Resource/editor.yaml"
    "${CMAKE_CURRENT_SOURCE_DIR}/../../../../../Engine/Resources/Resource/profiler.yaml"
    "${CMAKE_CURRENT_SOURCE_DIR}/../../../../../Engine/Resources/Resource/render.managed.yaml"
    "${CMAKE_CURRENT_SOURCE_DIR}/../../../../../Engine/Resources/hlslcc.yaml"
    "${CMAKE_CURRENT_SOURCE_DIR}/../../../../../CMake/StageRuntime.cmake"
    # The staging script is now the implementation; the .cmake file only forwards to it.
    "${CMAKE_CURRENT_SOURCE_DIR}/../../../../../Engine/Tools/Build/StageRuntime.ps1")

set(STAGE_STAMP "${CMAKE_CURRENT_BINARY_DIR}/stage-$<CONFIG>.stamp")

add_custom_command(
    OUTPUT "${STAGE_STAMP}"
    COMMAND ${CMAKE_COMMAND}
        -DENGINE_RUN_DIR=${ENGINE_RUN_DIR}
        -DENGINE_SOURCE_DIR=${CMAKE_CURRENT_SOURCE_DIR}/../../../../..
        -DCONFIG=$<CONFIG>
        -P ${CMAKE_CURRENT_SOURCE_DIR}/../../../../../CMake/StageRuntime.cmake
    COMMAND ${CMAKE_COMMAND} -E touch "${STAGE_STAMP}"
    DEPENDS ${STAGE_CONFIG_INPUTS}
    COMMENT "Staging run directory"
    VERBATIM)

add_custom_target(StageRuntime ALL DEPENDS "${STAGE_STAMP}")
