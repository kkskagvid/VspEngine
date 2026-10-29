vsp_add_module(VspCore "${CMAKE_CURRENT_SOURCE_DIR}"
    DEPENDS VspTpICU VspTpFmt)

# The profiler is a compile-time option: its API and implementation always
# exist, but a build with ENGINE_ENABLE_PROFILER=0 compiles the no-op path.
if(ENGINE_ENABLE_PROFILER)
    target_compile_definitions(VspCore PUBLIC ENGINE_ENABLE_PROFILER=1)
else()
    target_compile_definitions(VspCore PUBLIC ENGINE_ENABLE_PROFILER=0)
endif()