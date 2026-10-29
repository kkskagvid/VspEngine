# ---------------------------------------------------------------------------
# Third-party dependencies. Everything is consumed as an imported target so a
# module only names the library it uses.
# ---------------------------------------------------------------------------
add_library(VspTpFmt INTERFACE)
target_include_directories(VspTpFmt INTERFACE "${ENGINE_THIRDPARTY_DIR}/fmt/include")

add_library(VspTpGlm INTERFACE)
target_include_directories(VspTpGlm INTERFACE "${ENGINE_THIRDPARTY_DIR}/glm")

add_library(VspTpVulkan INTERFACE)
target_include_directories(VspTpVulkan INTERFACE "${ENGINE_THIRDPARTY_DIR}/Vulkan/Include")
target_link_libraries(VspTpVulkan INTERFACE "${ENGINE_BINARIES_DIR}/Vulkun/vulkan-1.lib")

# FreeType ships as a release/debug pair of static libraries.
add_library(VspTpFreeType INTERFACE)
target_include_directories(VspTpFreeType INTERFACE "${ENGINE_THIRDPARTY_DIR}/FreeType2/freetype-2.14.3/include")
target_link_libraries(VspTpFreeType INTERFACE
    $<$<CONFIG:Debug>:${ENGINE_BINARIES_DIR}/freetype/freetyped.lib>
    $<$<NOT:$<CONFIG:Debug>>:${ENGINE_BINARIES_DIR}/freetype/freetype.lib>)

# ICU static libraries; U_STATIC_IMPLEMENTATION is required by the headers.
add_library(VspTpICU INTERFACE)
target_include_directories(VspTpICU INTERFACE "${ENGINE_THIRDPARTY_DIR}/ICU/icu4c-77_1/include")
target_compile_definitions(VspTpICU INTERFACE U_STATIC_IMPLEMENTATION)
target_link_libraries(VspTpICU INTERFACE
    $<$<CONFIG:Debug>:${ENGINE_BINARIES_DIR}/ICU/icud.lib>
    $<$<NOT:$<CONFIG:Debug>>:${ENGINE_BINARIES_DIR}/ICU/icu.lib>
    advapi32)

# The .NET hosting headers used by DotnetHost.
add_library(VspTpDotNetHosting INTERFACE)
target_include_directories(VspTpDotNetHosting INTERFACE "${ENGINE_THIRDPARTY_DIR}/dotnet/runtime10.0.10")
