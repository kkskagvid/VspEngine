# ---------------------------------------------------------------------------
# Managed (C#) projects
# ---------------------------------------------------------------------------
# The managed assemblies are built by the .NET SDK; CMake owns their ORDER and
# makes them part of the default build so a run directory is complete after one
# build. The dependency direction of the assemblies is enforced by their
# ProjectReference graph (Engine.Managed.UI -> Engine.Managed, Editor ->
# Engine.Managed.UI -> Engine.Managed, GameAssembly -> the same, Profiler ->
# UI), never by CMake.
#
# dotnet writes the assemblies straight into ENGINE_RUN_DIR (the shared run
# directory), which is why no copy step is needed here.
# ---------------------------------------------------------------------------

find_program(DOTNET_EXECUTABLE NAMES dotnet
    PATHS "C:/Program Files/dotnet" "$ENV{DOTNET_ROOT}")

if(NOT DOTNET_EXECUTABLE)
    message(WARNING "dotnet was not found: the managed assemblies will not be built.")
    return()
endif()

# vsp_add_managed_project(<target> <csproj-path> [DEPENDS <target>...])
function(vsp_add_managed_project target csproj)
    cmake_parse_arguments(ARG "" "" "DEPENDS" ${ARGN})
    add_custom_target(${target} ALL
        COMMAND "${CMAKE_COMMAND}" -E env
                "DOTNET_CLI_HOME=${CMAKE_BINARY_DIR}/dotnet-home"
                "DOTNET_CLI_TELEMETRY_OPTOUT=1"
                "DOTNET_NOLOGO=1"
                "DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1"
                # -m:1: the sandbox used by CI/agent builds cannot open the
                # named pipes MSBuild's multi-process nodes use; a single node
                # builds the same assemblies deterministically.
                "${DOTNET_EXECUTABLE}" build "${csproj}"
                -c $<CONFIG> -m:1 -v:minimal -nologo
        WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
        COMMENT "Building managed assembly: ${target}"
        VERBATIM)
    if(ARG_DEPENDS)
        add_dependencies(${target} ${ARG_DEPENDS})
    endif()
    set_target_properties(${target} PROPERTIES FOLDER "Managed")
endfunction()