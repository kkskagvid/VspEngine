cmake_minimum_required(VERSION 3.25)

# ---------------------------------------------------------------------------
# VspEngine - CMake project
#
# Native runtime layout (Engine/Source/Runtime):
#   Core       leaf: logging, math, containers, platform API, errors, events,
#              jobs, profiler, CPU allocators
#   RHI        render hardware interface + command list + GPU allocator API
#   VulkanRHI  Vulkan implementation of RHI (private headers stay internal)
#   Resource   resource handles, loading, VFS/file system, serialization
#   World      entity/component data, transforms, scene queries
#   Physics    physics implementation (World data + Core)
#   UI         native UI: layout engine, draw list, widget commands, text
#   Render     render pipeline pieces + UIRenderer (pulls World/Resource/RHI)
#   Platforms  platform API implementation, registered with Core at startup
#   DotnetHost managed runtime host (hostfxr / AssemblyLoadContext / GCHandle)
#   Interop    C ABI exports, handle mapping, callback dispatch
#   EngineHost EngineHost.dll - the ONLY dynamic library: aggregates the
#              static modules, owns the lifecycle, exposes EngineHost_* C ABI
#   Launch     Launch_Game.exe / Launch_Editor.exe - isomorphic application
#              shells that load EngineHost.dll, read a manifest and run the loop
# ---------------------------------------------------------------------------

project(VspEngine LANGUAGES CXX C)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
set(CMAKE_C_STANDARD 11)

if(NOT CMAKE_CONFIGURATION_TYPES AND NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE Debug CACHE STRING "Build type" FORCE)
endif()

option(ENGINE_ENABLE_PROFILER "Build the profiler API + managed profiler assembly" ON)
option(ENGINE_BUILD_TESTS "Build the managed test assembly" ON)
option(ENGINE_BUILD_PROGRAMS "Build the HLSLCC/VspBuildTool programs" ON)

# All binaries are staged into one run directory so that EngineHost.dll, the
# two Launch executables, the managed assemblies and the resources sit next to
# each other - exactly the layout Launch expects at runtime.
if(CMAKE_CONFIGURATION_TYPES)
    set(ENGINE_RUN_DIR "${CMAKE_CURRENT_SOURCE_DIR}/Engine/Binaries/$<CONFIG>")
else()
    set(ENGINE_RUN_DIR "${CMAKE_CURRENT_SOURCE_DIR}/Engine/Binaries/${CMAKE_BUILD_TYPE}")
endif()
set(CMAKE_RUNTIME_OUTPUT_DIRECTORY "${ENGINE_RUN_DIR}")
set(CMAKE_LIBRARY_OUTPUT_DIRECTORY "${ENGINE_RUN_DIR}")
set(CMAKE_ARCHIVE_OUTPUT_DIRECTORY "${ENGINE_RUN_DIR}/lib")

set(ENGINE_RUNTIME_DIR "${CMAKE_CURRENT_SOURCE_DIR}/Engine/Source/Runtime" CACHE PATH "Runtime sources")
set(ENGINE_THIRDPARTY_DIR "${CMAKE_CURRENT_SOURCE_DIR}/Engine/Source/Thirdparty" CACHE PATH "Third-party sources")
set(ENGINE_BINARIES_DIR "${CMAKE_CURRENT_SOURCE_DIR}/Engine/Binaries" CACHE PATH "Third-party binaries")

list(APPEND CMAKE_MODULE_PATH "${CMAKE_CURRENT_SOURCE_DIR}/CMake")

include(EngineThirdParty)
include(EngineModule)
include(Managed)

if(WIN32)
    add_compile_definitions(UNICODE _UNICODE)
endif()

enable_testing()

add_subdirectory(Engine/Source/Runtime/Core)
add_subdirectory(Engine/Source/Runtime/Platforms)
add_subdirectory(Engine/Source/Runtime/RHI)
add_subdirectory(Engine/Source/Runtime/VulkanRHI)
add_subdirectory(Engine/Source/Runtime/Resource)
add_subdirectory(Engine/Source/Runtime/World)
add_subdirectory(Engine/Source/Runtime/Physics)
add_subdirectory(Engine/Source/Runtime/UI)
add_subdirectory(Engine/Source/Runtime/Render)
add_subdirectory(Engine/Source/Runtime/DotnetHost)
add_subdirectory(Engine/Source/Runtime/Interop)
add_subdirectory(Engine/Source/Runtime/EngineHost)  # enabled after EngineHost sources land
add_subdirectory(Engine/Source/Runtime/Launch)
add_subdirectory(Engine/Source/Runtime/Managed)

# Launch loads EngineHost.dll with LoadLibrary at runtime, so there is no link
# dependency CMake could infer. Make the build-time dependency explicit: a
# Launch executable is useless without the host runtime next to it.
if(TARGET EngineHost)
    add_dependencies(Launch_Game EngineHost)
    add_dependencies(Launch_Editor EngineHost)
endif()

# A Launch executable is only useful in a run directory that also contains the
# managed assemblies the manifest names, so building one builds the managed
# layer too (it is incremental after the first time).
if(TARGET ManagedAssemblies)
    add_dependencies(Launch_Game ManagedAssemblies)
    add_dependencies(Launch_Editor ManagedAssemblies)
endif()  # enabled after Launch sources land

if(ENGINE_BUILD_PROGRAMS)
    add_subdirectory(Engine/Source/Programs)
endif()