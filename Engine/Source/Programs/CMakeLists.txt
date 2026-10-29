# ---------------------------------------------------------------------------
# Programs: offline tools (part of the project, not of the runtime).
#
#   HLSLCCLib  the HLSL -> SPIR-V/shader-container compiler library
#   HLSLCC     the command-line front end the build pipeline invokes
#   VspBuildTool  the project build driver
#
# HLSLCC loads dxcompiler.dll at RUNTIME (DxcCompilerApi), so the executable
# needs the DirectX-Headers at compile time and no link-time DXC library.
# ---------------------------------------------------------------------------
add_subdirectory(HLSLCC)
add_subdirectory(VspBuildTool)
