# World owns the scene data model: entities, components, transforms and the
# asset objects a scene references (mesh/material/shader). It depends on Core
# only - no RHI header, no renderer, no resource loader.
vsp_add_module(VspWorld "${CMAKE_CURRENT_SOURCE_DIR}" DEPENDS VspCore)
