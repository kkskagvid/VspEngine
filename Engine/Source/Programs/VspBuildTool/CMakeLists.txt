add_executable(VspBuildTool
    BuildToolPathConfiguration.cpp
    VspBuildTool.cpp)
target_compile_features(VspBuildTool PRIVATE cxx_std_20)
target_compile_options(VspBuildTool PRIVATE
    $<$<CXX_COMPILER_ID:MSVC>:/utf-8>
    $<$<CXX_COMPILER_ID:MSVC>:/permissive->
    $<$<CXX_COMPILER_ID:MSVC>:/W3>
    $<$<CXX_COMPILER_ID:MSVC>:/EHsc>)
target_compile_definitions(VspBuildTool PRIVATE _HAS_EXCEPTIONS=0 _CRT_SECURE_NO_WARNINGS)
set_target_properties(VspBuildTool PROPERTIES FOLDER "Programs")
