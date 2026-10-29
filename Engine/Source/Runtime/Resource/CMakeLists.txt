# Resource owns the loading/serialization/VFS layer. It turns files on disk
# into the scene's asset objects, so it depends on World (and Core); the shader
# loader validates its reflected bindings against the RHI binding model.
vsp_add_module(VspResource "${CMAKE_CURRENT_SOURCE_DIR}" DEPENDS VspWorld VspRHI VspCore)
