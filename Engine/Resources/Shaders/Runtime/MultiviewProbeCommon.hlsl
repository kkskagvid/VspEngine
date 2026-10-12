// ---------------------------------------------------------------------------
// MultiviewProbeCommon - the shared half of MultiviewProbe.vsf.
//
// The probe is the engine's own MULTIVIEW shader: a full-screen triangle whose
// fragment stage writes the VIEW it is filling into the colour, so a test can
// read a pixel of each array layer back and see that the layers really were
// filled by ONE pass with a per-view value.
//
// That value comes from SV_ViewID - the Vulkan ViewIndex builtin - which is why
// HLSLCC compiles every shader at shader model 6.1 (see its ShaderReflection.cpp:
// 6.0 refuses the semantic).
// ---------------------------------------------------------------------------

struct MultiviewProbeVertexOutput
{
    float4 Position : SV_Position;
};

// Views the probe can tell apart. The engine's own cap is 8
// (VulkanRenderer::k_nMaxMultiviewViewCount), so eight distinct values are all a
// run can ever need, and they are spaced far enough apart that an 8-bit
// attachment cannot round one into the next.
#define MULTIVIEW_PROBE_VIEW_STEP 0.0625f

MultiviewProbeVertexOutput ProbeVertex(uint vertexId : SV_VertexID)
{
    // The full-screen triangle every full-screen pass in this engine draws: the
    // corners come from the vertex index, so no vertex buffer is involved.
    MultiviewProbeVertexOutput output;
    float2 corner = float2((vertexId << 1u) & 2u, vertexId & 2u);
    output.Position = float4(corner * 2.0f - 1.0f, 0.0f, 1.0f);
    return output;
}

// The grey this run's view index has to read back as. ONE pass writes every
// view, and the only thing that differs between the views is this number: the
// view index the pass gave the stage, times the step the DRAW supplied in the
// engine's per-draw block (MultiviewProbe.vsf passes MULTIVIEW_PROBE_VIEW_STEP).
float MultiviewProbeValue(uint viewId, float fViewStep)
{
    return float(viewId + 1u) * fViewStep;
}
