# ---------------------------------------------------------------------------
# vsp_add_module(<target> <module-directory> ...)
#
# Every runtime module is a STATIC library. Its public headers live under
# <Module>/Public and are the only include directory a dependent target sees;
# <Module>/Internal is added PRIVATE, so an internal header cannot be reached
# from another module - the compiler fails the include instead of silently
# letting a module reach into another one's implementation.
# ---------------------------------------------------------------------------
function(vsp_add_module target module_directory)
    cmake_parse_arguments(ARG "" "" "DEPENDS;SOURCES;PUBLIC_INCLUDE_DIRS;PRIVATE_INCLUDE_DIRS;DEFINITIONS" ${ARGN})

    file(GLOB_RECURSE _module_sources CONFIGURE_DEPENDS
        "${module_directory}/Src/*.cpp"
        "${module_directory}/Src/*.c")
    if(ARG_SOURCES)
        list(APPEND _module_sources ${ARG_SOURCES})
    endif()

    add_library(${target} STATIC ${_module_sources})

    target_include_directories(${target}
        PUBLIC
            "${module_directory}/Public"
            ${ARG_PUBLIC_INCLUDE_DIRS}
        PRIVATE
            "${module_directory}/Internal"
            ${ARG_PRIVATE_INCLUDE_DIRS})

    target_compile_features(${target} PUBLIC cxx_std_20)
    target_compile_options(${target} PRIVATE
        $<$<CXX_COMPILER_ID:MSVC>:/utf-8>
        $<$<CXX_COMPILER_ID:MSVC>:/permissive->
        $<$<CXX_COMPILER_ID:MSVC>:/W3>
        $<$<CXX_COMPILER_ID:MSVC>:/EHsc>
        $<$<CXX_COMPILER_ID:MSVC>:/MP>)

    if(ARG_DEFINITIONS)
        target_compile_definitions(${target} PRIVATE ${ARG_DEFINITIONS})
    endif()

    if(ARG_DEPENDS)
        target_link_libraries(${target} PUBLIC ${ARG_DEPENDS})
    endif()

    set_target_properties(${target} PROPERTIES
        POSITION_INDEPENDENT_CODE ON
        FOLDER "Runtime")

    source_group(TREE "${module_directory}" FILES ${_module_sources})
endfunction()

# vsp_add_exe(<target> <module-directory> [SOURCES ...])
function(vsp_add_exe target module_directory)
    cmake_parse_arguments(ARG "" "" "SOURCES;DEPENDS;DEFINITIONS" ${ARGN})
    file(GLOB_RECURSE _exe_sources CONFIGURE_DEPENDS
        "${module_directory}/Src/*.cpp"
        "${module_directory}/Src/*.c")
    add_executable(${target} ${_exe_sources} ${ARG_SOURCES})
    target_include_directories(${target} PRIVATE "${module_directory}/Public" "${module_directory}/Internal")
    target_compile_features(${target} PRIVATE cxx_std_20)
    target_compile_options(${target} PRIVATE
        $<$<CXX_COMPILER_ID:MSVC>:/utf-8>
        $<$<CXX_COMPILER_ID:MSVC>:/permissive->
        $<$<CXX_COMPILER_ID:MSVC>:/W3>
        $<$<CXX_COMPILER_ID:MSVC>:/EHsc>
        $<$<CXX_COMPILER_ID:MSVC>:/MP>)
    if(ARG_DEFINITIONS)
        target_compile_definitions(${target} PRIVATE ${ARG_DEFINITIONS})
    endif()
    if(ARG_DEPENDS)
        target_link_libraries(${target} PRIVATE ${ARG_DEPENDS})
    endif()
    set_target_properties(${target} PROPERTIES FOLDER "Launch")
endfunction()
