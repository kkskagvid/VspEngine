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

float4 ForwardFragment(SurfacePoint input) : SV_Target0
{
    float3 n = normalize(input.normal);
    float diffuse = saturate(dot(n, SafeNormalize(-LightDirection.xyz)));
    return float4(BaseColor.rgb * (Surface.z + diffuse * Sun(input.world, n)), BaseColor.a);
}

float4 ToonFragment(SurfacePoint input) : SV_Target0
{
    float3 n = normalize(input.normal);
    float diffuse = saturate(dot(n, SafeNormalize(-LightDirection.xyz)));
    float bands = max(2.0, Surface.w);
    float level = min(bands - 1, floor(diffuse * bands)) / (bands - 1);
    float rim = smoothstep(0.63, 0.71, 1 - saturate(dot(n, ViewDirection(input.world))));
    float3 fill = lerp(float3(0.48, 0.56, 1.0), float3(1.0, 0.93, 0.79), level);
    float3 color = BaseColor.rgb * fill * (Surface.z + level * Sun(input.world, n));
    return float4(color + rim * Style.y * float3(1, 0.84, 0.58), BaseColor.a);
}

float4 OutlineFragment(SurfacePoint input) : SV_Target0
{
    return BaseColor;
}

float4 PbrFragment(SurfacePoint input) : SV_Target0
{
    const float pi = 3.14159265;
    float3 n = normalize(input.normal);
    float3 v = ViewDirection(input.world);
    float3 l = SafeNormalize(-LightDirection.xyz);
    float3 h = SafeNormalize(v + l, n);
    float nl = saturate(dot(n, l));
    float nv = max(0.0001, saturate(dot(n, v)));
    float nh = saturate(dot(n, h));
    float vh = saturate(dot(v, h));
    float metal = saturate(Surface.x);
    float rough = clamp(Surface.y, 0.04, 1.0);
    float alpha = rough * rough;
    float a2 = alpha * alpha;
    float d = nh * nh * (a2 - 1) + 1;
    float distribution = a2 / max(pi * d * d, 1e-10);
    float visibility = 0.5 / max(1e-5,
        nl * sqrt(nv * nv * (1 - a2) + a2) + nv * sqrt(nl * nl * (1 - a2) + a2));
    float3 f0 = lerp(float3(0.04, 0.04, 0.04), BaseColor.rgb, metal);
    float3 fresnel = f0 + (1 - f0) * pow(1 - vh, 5);
    float3 specular = distribution * visibility * fresnel;
    float3 diffuse = (1 - fresnel) * (1 - metal) * BaseColor.rgb / pi;
    float3 reflection = reflect(-v, n);
    float3 environment = lerp(float3(0.38, 0.31, 0.27), float3(1.05, 1.32, 1.7), reflection.y * 0.5 + 0.5);
    float3 indirect = Surface.z * (BaseColor.rgb * (1 - metal) + environment * f0 * (1 - 0.5 * rough));
    return float4(indirect + (diffuse + specular) * Sun(input.world, n) * nl, BaseColor.a);
}
