#ifndef CARDSCHAOS_CARD_LIT_INPUT_INCLUDED
#define CARDSCHAOS_CARD_LIT_INPUT_INCLUDED

// Brings in _BaseMap / _BumpMap declarations and the helpers that the shared URP
// ShadowCaster / DepthOnly / DepthNormals passes rely on.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"

// Every material property lives in this one block so the SRP Batcher can batch
// all card materials together - they only differ by texture references.
CBUFFER_START(UnityPerMaterial)
    float4 _FrontTex_ST;
    float4 _BackTex_ST;
    float4 _BaseMap_ST;
    half4  _BaseColor;
    half4  _EdgeTint;
    half   _Smoothness;
    half   _Metallic;
    half   _EdgeDarken;
    half   _MipBias;
    half   _InspectSharpen;
    half   _Grayscale;
    half   _EnvOcclusion;
    half4  _InspectFill;
    half   _Cutoff;
CBUFFER_END

// Deliberately outside the block above, and deliberately absent from the shader's Properties: it
// is a global, set once for the whole room, so the gloss of 1,500 authored materials can be pulled
// back without rewriting a single one of them. Written as a reduction rather than a scale because
// a global nobody has set reads as zero, and zero has to mean "leave the materials alone".
half _CardGlossReduction;

TEXTURE2D(_FrontTex);
SAMPLER(sampler_FrontTex);
float4 _FrontTex_TexelSize;
TEXTURE2D(_BackTex);
SAMPLER(sampler_BackTex);
float4 _BackTex_TexelSize;

#endif
