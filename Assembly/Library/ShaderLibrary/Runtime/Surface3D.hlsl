#include <Vsp/Surface.hlsl>

float4 ForwardFragment(SurfacePoint input) : SV_Target0
{
    float3 n = normalize(input.normal);
    float diffuse = saturate(dot(n, SafeNormalize(-LightDirection.xyz)));
    return float4(BaseColor.rgb * (Surface.z + diffuse * Sun(input.world, n)), BaseColor.a);
}
