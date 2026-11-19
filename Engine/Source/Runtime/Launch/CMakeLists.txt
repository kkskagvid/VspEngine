# ---------------------------------------------------------------------------
# Launch_Game.exe and Launch_Editor.exe
#
# The two executables are COMPLETELY isomorphic: one host translation unit is
# compiled twice, and the only difference is the manifest file name the shell
# reads (game.manifest / editor.manifest).
# ---------------------------------------------------------------------------
set(LAUNCH_SOURCES
    "${CMAKE_CURRENT_SOURCE_DIR}/Src/LaunchHost.cpp"
    "${CMAKE_CURRENT_SOURCE_DIR}/Src/Windows/LaunchEntry.cpp")

foreach(_launch_target IN ITEMS Launch_Game Launch_Editor)
    add_executable(${_launch_target} ${LAUNCH_SOURCES})
    target_include_directories(${_launch_target} PRIVATE
        "${CMAKE_CURRENT_SOURCE_DIR}/Public"
        "${CMAKE_CURRENT_SOURCE_DIR}/Internal"
        # The Launch shell may include ONLY the POD C ABI header of EngineHost:
        # that is its single build-time dependency on the runtime.
        "${ENGINE_RUNTIME_DIR}/Host/Engine/Public")
    target_compile_features(${_launch_target} PRIVATE cxx_std_20)
    target_compile_options(${_launch_target} PRIVATE
        $<$<CXX_COMPILER_ID:MSVC>:/utf-8>
        $<$<CXX_COMPILER_ID:MSVC>:/permissive->
        $<$<CXX_COMPILER_ID:MSVC>:/W3>
        $<$<CXX_COMPILER_ID:MSVC>:/EHsc>
        $<$<CXX_COMPILER_ID:MSVC>:/MP>)
    target_link_libraries(${_launch_target} PRIVATE user32 shell32 advapi32)
    # Windows application shell: wWinMain, no console window. The engine log is
    # the process's own output (console backends from EngineHost + the log file).
    set_target_properties(${_launch_target} PROPERTIES FOLDER "Launch" WIN32_EXECUTABLE TRUE)
endforeach()

target_compile_definitions(Launch_Game PRIVATE VSP_MANIFEST_FILE_NAME="game.manifest")
target_compile_definitions(Launch_Editor PRIVATE VSP_MANIFEST_FILE_NAME="editor.manifest")

if(WIN32)
    target_sources(Launch_Game PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/Resource/Launch.rc")
    target_sources(Launch_Editor PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/Resource/Launch.rc")
endif()

add_custom_command(TARGET Launch_Game POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E copy_if_different
            "${CMAKE_CURRENT_SOURCE_DIR}/Manifests/game.manifest"
            "${ENGINE_RUN_DIR}/game.manifest"
    COMMAND ${CMAKE_COMMAND} -E copy_if_different
            "${CMAKE_CURRENT_SOURCE_DIR}/Config/Launch.runtimeconfig.json"
            "${ENGINE_RUN_DIR}/Launch.runtimeconfig.json"
    VERBATIM)
add_custom_command(TARGET Launch_Editor POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E copy_if_different
            "${CMAKE_CURRENT_SOURCE_DIR}/Manifests/editor.manifest"
            "${ENGINE_RUN_DIR}/editor.manifest"
    COMMAND ${CMAKE_COMMAND} -E copy_if_different
            "${CMAKE_CURRENT_SOURCE_DIR}/Config/Launch.runtimeconfig.json"
            "${ENGINE_RUN_DIR}/Launch.runtimeconfig.json"
    VERBATIM)