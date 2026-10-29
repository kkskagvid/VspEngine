set(HLSLCC_SOURCES
    CommandLine.cpp
    Compiler.cpp
    DxcCompilerApi.cpp
    FilePathUtility.cpp
    IncludeResolver.cpp
    PathConfiguration.cpp
    Result.cpp
    ShaderDefinition.cpp
    ShaderOutputWriter.cpp
    ShaderReflection.cpp
    ShaderSourceInjector.cpp
    SpirvBindingAssigner.cpp
    SpirvReflectionReader.cpp
    VspShaderFile.cpp
    VsfoWriter.cpp)

add_library(HLSLCCLib STATIC ${HLSLCC_SOURCES})
target_include_directories(HLSLCCLib PUBLIC
    "${CMAKE_CURRENT_SOURCE_DIR}"
    "${CMAKE_SOURCE_DIR}/Engine/Source"
    "${ENGINE_THIRDPARTY_DIR}/dxc/inc")
target_compile_features(HLSLCCLib PUBLIC cxx_std_20)
target_compile_options(HLSLCCLib PRIVATE
    $<$<CXX_COMPILER_ID:MSVC>:/utf-8>
    $<$<CXX_COMPILER_ID:MSVC>:/permissive->
    $<$<CXX_COMPILER_ID:MSVC>:/W3>
    $<$<CXX_COMPILER_ID:MSVC>:/EHsc>)
target_compile_definitions(HLSLCCLib PRIVATE _HAS_EXCEPTIONS=0 _CRT_SECURE_NO_WARNINGS)
set_target_properties(HLSLCCLib PROPERTIES FOLDER "Programs")

add_executable(HLSLCC HLSLCC.cpp)
target_link_libraries(HLSLCC PRIVATE HLSLCCLib)
target_compile_features(HLSLCC PRIVATE cxx_std_20)
target_compile_options(HLSLCC PRIVATE
    $<$<CXX_COMPILER_ID:MSVC>:/utf-8>
    $<$<CXX_COMPILER_ID:MSVC>:/permissive->
    $<$<CXX_COMPILER_ID:MSVC>:/W3>
    $<$<CXX_COMPILER_ID:MSVC>:/EHsc>)
target_compile_definitions(HLSLCC PRIVATE _HAS_EXCEPTIONS=0 _CRT_SECURE_NO_WARNINGS)
set_target_properties(HLSLCC PROPERTIES FOLDER "Programs")

# The builtin shader library ships next to HLSLCC.exe: a shader includes
# <Vsp/...> and the compiler resolves it from this directory.
add_custom_command(TARGET HLSLCC POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E copy_directory
            "${CMAKE_CURRENT_SOURCE_DIR}/../../../Resources/Shaders/Builtin"
            "${ENGINE_RUN_DIR}/Builtin"
    VERBATIM)