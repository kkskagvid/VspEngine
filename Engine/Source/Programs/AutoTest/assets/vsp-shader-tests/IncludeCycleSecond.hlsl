// The other half of the cycle: includes the first, closing the loop.
#include "IncludeCycleFirst.hlsl"

float4 PassFragment() : SV_Target0
{
    return float4(1.0f, 1.0f, 1.0f, 1.0f);
}
