// ---------------------------------------------------------------------------
// EntryPointInIncludeCommon.hlsl - the entry points of EntryPointInIncludeTest.vsf.
//
// Both of them are DEFINED HERE, not in the .vsf's Pass block: the Pass only names
// them with #pragma vertex / #pragma fragment and includes this file. Nothing
// about this file is special - it is what "an entry point may live in an include"
// looks like.
// ---------------------------------------------------------------------------

#ifndef VSP_ENTRY_POINT_IN_INCLUDE_INCLUDED
#define VSP_ENTRY_POINT_IN_INCLUDE_INCLUDED

struct IncludedVertexInput
{
    float2 Position : POSITION;
};

struct IncludedVertexOutput
{
    float4 Position : SV_Position;
};

#include <Vsp/ConstantBuffer.hlsl>

// The engine's camera block, opened with the engine's own name so it lands on the
// frame's binding.
CONSTANT_BUFFER(PerCamera)
    column_major float4x4 ViewProjectionMatrix;
    column_major float4x4 ViewMatrix;
    column_major float4x4 ProjectionMatrix;
    column_major float4x4 CameraToWorldMatrix;
CONSTANT_BUFFER_END

IncludedVertexOutput IncludedPassVertex(IncludedVertexInput input)
{
    IncludedVertexOutput output;
    output.Position = mul(ViewProjectionMatrix, float4(input.Position, 0.0f, 1.0f));
    return output;
}

float4 IncludedPassFragment() : SV_Target0
{
    return float4(1.0f, 1.0f, 1.0f, 1.0f);
}

#endif // VSP_ENTRY_POINT_IN_INCLUDE_INCLUDED
