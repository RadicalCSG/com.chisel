// The Chisel paint test shaders are URP Lit with the paint applied to its albedo. A pass includes URP's own Lit pass
// through this file, and only the step that reads the surface is replaced, so the paint shaders light, shadow, fog and
// expose exactly like Lit in every URP version.
//   CHISEL_PAINT_GBUFFER: the deferred (GBuffer) pass, otherwise the forward pass
//   CHISEL_PAINT_VALUE:   TEXCOORD2.x from 0 to 1 goes from the albedo to _ValueColor, otherwise the albedo is
//                         multiplied by the vertex color
#ifndef CHISEL_PAINT_COMMON_INCLUDED
#define CHISEL_PAINT_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"

#if defined(CHISEL_PAINT_VALUE)
// Outside Lit's UnityPerMaterial buffer, which can't be extended: the Value shader isn't SRP Batcher compatible
half4 _ValueColor;
#endif

// The paint of the fragment being shaded; set before Lit's fragment runs and read when it reads the surface
static half4  s_ChiselPaintColor = half4(1, 1, 1, 1);
static float4 s_ChiselPaintValue = float4(0, 0, 0, 0);

void ChiselPaintSurfaceData(float2 uv, out SurfaceData surfaceData)
{
    InitializeStandardLitSurfaceData(uv, surfaceData);
#if defined(CHISEL_PAINT_VALUE)
    surfaceData.albedo = lerp(surfaceData.albedo, _ValueColor.rgb, saturate(s_ChiselPaintValue.x));
#else
    surfaceData.albedo *= s_ChiselPaintColor.rgb;
#endif
}

// Lit's passes read their surface through this name
#define InitializeStandardLitSurfaceData ChiselPaintSurfaceData

#if defined(CHISEL_PAINT_GBUFFER)
    #include "Packages/com.unity.render-pipelines.universal/Shaders/LitGBufferPass.hlsl"
#else
    #include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"
#endif

// Lit's vertex input with the paint channels: the vertex color and TEXCOORD2
struct ChiselPaintAttributes
{
    float4 positionOS       : POSITION;
    float3 normalOS         : NORMAL;
    float4 tangentOS        : TANGENT;
    float2 texcoord         : TEXCOORD0;
    float2 staticLightmapUV : TEXCOORD1;
    float4 paintValue       : TEXCOORD2;
    half4  paintColor       : COLOR;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct ChiselPaintVaryings
{
    Varyings lit;
    half4    paintColor : CHISELPAINTCOLOR;
    float4   paintValue : CHISELPAINTVALUE;
};

ChiselPaintVaryings ChiselPaintVertex(ChiselPaintAttributes input)
{
    Attributes lit = (Attributes)0;
    lit.positionOS       = input.positionOS;
    lit.normalOS         = input.normalOS;
    lit.tangentOS        = input.tangentOS;
    lit.texcoord         = input.texcoord;
    lit.staticLightmapUV = input.staticLightmapUV;
#if UNITY_VERSION < 700000
    lit.dynamicLightmapUV = input.paintValue.xy;    // the same mesh channel
#endif
    UNITY_TRANSFER_INSTANCE_ID(input, lit);

    ChiselPaintVaryings output;
#if defined(CHISEL_PAINT_GBUFFER)
    output.lit = LitGBufferPassVertex(lit);
#else
    output.lit = LitPassVertex(lit);
#endif
    output.paintColor = input.paintColor;
    output.paintValue = input.paintValue;
    return output;
}

#if defined(CHISEL_PAINT_GBUFFER)
GBufferFragOutput ChiselPaintFragment(ChiselPaintVaryings input)
{
    s_ChiselPaintColor = input.paintColor;
    s_ChiselPaintValue = input.paintValue;
    return LitGBufferPassFragment(input.lit);
}
#else
void ChiselPaintFragment(
    ChiselPaintVaryings input
    , out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
)
{
    s_ChiselPaintColor = input.paintColor;
    s_ChiselPaintValue = input.paintValue;
    LitPassFragment(input.lit, outColor
#ifdef _WRITE_RENDERING_LAYERS
        , outRenderingLayers
#endif
    );
}
#endif

#endif
