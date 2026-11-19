# ---------------------------------------------------------------------------
# Managed assemblies (C#)
#
# Build order mirrors the dependency graph in the design:
#   Engine.Managed.dll
#     <- Engine.Managed.UI.dll
#        <- Engine.Managed.Profiler.dll   (optional plugin)
#        <- Editor.dll
#     <- GameAssembly.dll (user)
#   Engine.BuildTool.dll (the build tool's operations; standalone)
#   VspTests.dll (tests; optional)
# ---------------------------------------------------------------------------
set(MANAGED_DIR "${CMAKE_CURRENT_SOURCE_DIR}")
set(REPO_ROOT "${CMAKE_SOURCE_DIR}")

vsp_add_managed_project(ManagedEngine.Managed
    "${MANAGED_DIR}/Engine.Managed/Engine.Managed.csproj")

# The build tool's operations library. It is STANDALONE - it references no other
# managed module and nothing references it except the command line and the tests -
# so it is built on its own and can be exercised without an engine host.
vsp_add_managed_project(ManagedEngine.BuildTool
    "${MANAGED_DIR}/Engine.BuildTool/Engine.BuildTool.csproj")

vsp_add_managed_project(ManagedEngine.Managed.UI
    "${MANAGED_DIR}/Engine.Managed.UI/Engine.Managed.UI.csproj"
    DEPENDS ManagedEngine.Managed)

# The profiler assembly is always built: it is the editor's PLUGIN and the
# editor manifest names it. ENGINE_ENABLE_PROFILER only decides whether the
# native profiler records anything; the managed panel is valid either way.
vsp_add_managed_project(ManagedEngine.Managed.Profiler
    "${MANAGED_DIR}/Engine.Managed.Profiler/Engine.Managed.Profiler.csproj"
    DEPENDS ManagedEngine.Managed.UI)

vsp_add_managed_project(ManagedEditor
    "${MANAGED_DIR}/Editor/Editor.csproj"
    DEPENDS ManagedEngine.Managed.UI)

vsp_add_managed_project(ManagedGameAssembly
    "${REPO_ROOT}/Assembly/Assembly.csproj"
    DEPENDS ManagedEngine.Managed.UI)

if(ENGINE_BUILD_TESTS)
    vsp_add_managed_project(ManagedTests
        "${MANAGED_DIR}/Tests/VspTests.csproj"
        DEPENDS ManagedEditor ManagedGameAssembly)
endif()

# One umbrella target so the Launch executables can depend on "the managed
# part of the run directory" without naming every assembly.
add_custom_target(ManagedAssemblies ALL)
add_dependencies(ManagedAssemblies ManagedEngine.Managed ManagedEngine.Managed.UI ManagedEngine.Managed.Profiler ManagedEditor ManagedGameAssembly ManagedEngine.BuildTool)
if(ENGINE_BUILD_TESTS)
    add_dependencies(ManagedAssemblies ManagedTests)
endif()