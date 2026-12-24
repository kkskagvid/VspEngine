// One half of the cycle: includes the second, which includes this one again.
#include "IncludeCycleSecond.hlsl"

float4 PassVertex(float2 fPosition : POSITION) : SV_Position
{
    return float4(fPosition, 0.0f, 1.0f);
}
