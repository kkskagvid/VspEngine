vsp_add_module(VspPlatforms "${CMAKE_CURRENT_SOURCE_DIR}" DEPENDS VspCore)

# The platform services are Win32 calls, so the system import libraries are only
# linked for a Windows build. A second platform would add its own branch here
# instead of inheriting Windows libraries it does not have.
if(WIN32)
    target_link_libraries(VspPlatforms PUBLIC user32 gdi32 shell32 ole32 advapi32 dbghelp)
endif()
