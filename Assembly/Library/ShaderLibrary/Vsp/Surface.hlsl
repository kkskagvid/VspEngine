#include <Vsp/ConstantBuffer.hlsl>
#include <Vsp/Common.hlsl>
#include <Vsp/Shadow.hlsl>

CONSTANT_BUFFER(PreDraw)
    row_major float4x4 WorldMatrix;
    float4 BaseColor;
    float4 Surface; // metal, roughness, ambient, band count
    float4 Style;   // extrusion, rim
    row_major float4x4 NormalMatrix;
CONSTANT_BUFFER_END
CONSTANT_BUFFER(PerCamera)
    column_major float4x4 ViewProjectionMatrix;
    column_major float4x4 ViewMatrix;
    column_major float4x4 ProjectionMatrix;
    column_major float4x4 CameraToWorldMatrix;
CONSTANT_BUFFER_END
CONSTANT_BUFFER(Lighting)
    float4 LightDirection;
    float4 LightColor;
CONSTANT_BUFFER_END

struct MeshInput
{
    float3 position : POSITION;
    float3 normal : NORMAL;
};

struct SurfacePoint
{
    float4 clip : SV_Position;
    float3 world : TEXCOORD0;
    float3 normal : TEXCOORD1;
};

SurfacePoint SurfaceVertex(MeshInput input)
{
    SurfacePoint result;
    result.normal = SafeNormalize(mul((float3x3)NormalMatrix, input.normal), float3(0, 1, 0));
    result.world = mul(WorldMatrix, float4(input.position, 1)).xyz + Style.x * result.normal;
    result.clip = mul(ViewProjectionMatrix, float4(result.world, 1));
    return result;
}

float3 ViewDirection(float3 world)
{
    return SafeNormalize(CameraToWorldMatrix._m03_m13_m23 - world, float3(0, 0, 1));
}

float3 Sun(float3 world, float3 normal)
{
    return LightColor.rgb * LightDirection.w * GetShadowAttenuation(world, normal);
}
