#include <Vsp/Surface.hlsl>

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
