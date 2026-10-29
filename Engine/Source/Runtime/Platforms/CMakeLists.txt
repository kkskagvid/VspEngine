vsp_add_module(VspPlatforms "${CMAKE_CURRENT_SOURCE_DIR}" DEPENDS VspCore)
target_link_libraries(VspPlatforms PUBLIC user32 gdi32 shell32 ole32 advapi32 dbghelp)
