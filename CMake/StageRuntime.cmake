# ---------------------------------------------------------------------------
# StageRuntime.cmake
#
# Stages the files a run needs next to EngineHost.dll / Launch_*.exe:
#   - Resource/  (engine.json, launch.json)
#   - Shaders/   (compiled .vsfo containers)
#   - Assets/, Config/, Locales/, Ui/  (the game project's content)
#
# Invoked from EngineHost's POST_BUILD step. Every source directory is OPTIONAL:
# a checkout that has not built the content yet still produces a valid run
# directory (the engine reports the missing shader/content when it needs it).
#
# Parameters:
#   ENGINE_RUN_DIR      where the files go
#   ENGINE_SOURCE_DIR   repository root
#   CONFIG              Debug / Release
# ---------------------------------------------------------------------------

function(copy_tree_if_exists source destination)
    if(EXISTS "${source}")
        file(MAKE_DIRECTORY "${destination}")
        file(COPY "${source}/" DESTINATION "${destination}")
        message(STATUS "Staged ${source} -> ${destination}")
    endif()
endfunction()

copy_tree_if_exists("${ENGINE_SOURCE_DIR}/Engine/Resources/Resource" "${ENGINE_RUN_DIR}/Resource")
copy_tree_if_exists("${ENGINE_SOURCE_DIR}/Engine/Resources/Locales" "${ENGINE_RUN_DIR}/Locales")

if(CONFIG STREQUAL "Debug")
    set(_content_config "Debug_x64")
else()
    set(_content_config "Release_x64")
endif()
copy_tree_if_exists("${ENGINE_SOURCE_DIR}/Engine/Intermediate/Binaries/${_content_config}/Shaders" "${ENGINE_RUN_DIR}/Shaders")
copy_tree_if_exists("${ENGINE_SOURCE_DIR}/Engine/Intermediate/Binaries/${_content_config}/Builtin" "${ENGINE_RUN_DIR}/Builtin")

# The game project's content is authored under Assembly/Assets and staged with
# its source tree shape intact.
copy_tree_if_exists("${ENGINE_SOURCE_DIR}/Assembly/Assets" "${ENGINE_RUN_DIR}/Assets")
copy_tree_if_exists("${ENGINE_SOURCE_DIR}/Assembly/Assets/Resource/Config" "${ENGINE_RUN_DIR}/Config")
copy_tree_if_exists("${ENGINE_SOURCE_DIR}/Assembly/Assets/Resource/Locales" "${ENGINE_RUN_DIR}/Locales")
copy_tree_if_exists("${ENGINE_SOURCE_DIR}/Assembly/Assets/Resource/Ui" "${ENGINE_RUN_DIR}/Ui")
copy_tree_if_exists("${ENGINE_SOURCE_DIR}/Assembly/Project" "${ENGINE_RUN_DIR}/Project")
# The Vulkan loader. The engine calls vulkan-1.dll; stage the copy the repository
# carries, otherwise the one the Vulkan SDK provides (the build machine has it).
set(_vulkan_loader "${ENGINE_SOURCE_DIR}/Engine/Source/Thirdparty/Vulkan/Bin/vulkan-1.dll")
if(EXISTS "${_vulkan_loader}")
    file(COPY "${_vulkan_loader}" DESTINATION "${ENGINE_RUN_DIR}")
    message(STATUS "Staged ${_vulkan_loader} -> ${ENGINE_RUN_DIR}")
elseif(DEFINED ENV{VULKAN_SDK} AND EXISTS "$ENV{VULKAN_SDK}/Bin/vulkan-1.dll")
    file(COPY "$ENV{VULKAN_SDK}/Bin/vulkan-1.dll" DESTINATION "${ENGINE_RUN_DIR}")
    message(STATUS "Staged $ENV{VULKAN_SDK}/Bin/vulkan-1.dll -> ${ENGINE_RUN_DIR}")
endif()
