// The level portal's surface: an opaque, glowing vortex that fills its opening edge to edge, so
// nothing behind it shows through. A tunnel of swirling noise falls away into a bright core, two
// rings of runes turn in opposite directions, and the rim burns brightest - HDR values above the
// bloom threshold, so the scene's bloom does the glow.
Shader "CardsChaos/Portal"
{
    Properties
    {
        [HDR] _CoreColor ("Core", Color) = (4, 3.4, 6, 1)
        [HDR] _ColorA ("Swirl A", Color) = (0.55, 0.25, 1.6, 1)
        [HDR] _ColorB ("Swirl B", Color) = (0.15, 0.7, 1.8, 1)
        _DeepColor ("Deep", Color) = (0.03, 0.01, 0.09, 1)
        [HDR] _RimColor ("Rim", Color) = (3.2, 1.8, 5.5, 1)
        [HDR] _RuneColor ("Runes", Color) = (1.6, 2.4, 4.5, 1)
        [NoScaleOffset] _NoiseTex ("Noise (tileable)", 2D) = "gray" {}
        [NoScaleOffset] _RuneTex ("Rune strip", 2D) = "black" {}
        _Aspect ("Width / height", Float) = 0.45
        _Speed ("Speed", Float) = 1
        _Twist ("Twist", Float) = 2.2
        _RimWidth ("Rim width", Float) = 0.06
        _RuneRadius ("Rune ring radius", Float) = 0.78
        _Filaments ("Filaments", Range(0, 2)) = 1
        _RuneStrength ("Runes (outer, inner)", Vector) = (0.9, 0.6, 0, 0)
        _CoreStrength ("Core", Range(0, 2)) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);
            TEXTURE2D(_RuneTex); SAMPLER(sampler_RuneTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _CoreColor, _ColorA, _ColorB, _DeepColor, _RimColor, _RuneColor;
                float _Aspect, _Speed, _Twist, _RimWidth, _RuneRadius, _Filaments, _CoreStrength;
                float4 _RuneStrength;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            float Noise(float2 uv) { return SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uv).r; }

            half4 Frag(Varyings input) : SV_Target
            {
                float t = _Time.y * _Speed;

                // Centred, with the short side spanning -1..1, so the vortex stays round on a tall door and
                // the tunnel carries on up and down the rest of it.
                float2 p = (input.uv - 0.5) * 2.0;
                p.y /= max(_Aspect, 1e-3);
                float r = length(p);
                float a = atan2(p.y, p.x) / (2.0 * PI);

                // A tunnel: depth grows towards the middle, and it twists as it goes down.
                float depth = 0.35 / (r + 0.08);
                float2 tunnel = float2(a + depth * 0.12 * _Twist + t * 0.05, depth + t * 0.45);
                float n1 = Noise(tunnel * float2(2.0, 0.6));
                float n2 = Noise(float2(a * 3.0 - t * 0.11 + r * _Twist * 0.3, r * 1.5 - t * 0.2));
                float swirl = saturate(n1 * 0.65 + n2 * 0.55);

                // Bright filaments where the two layers agree.
                float filaments = pow(saturate(1.0 - abs(n1 - n2) * 4.0), 6.0) * _Filaments;

                float3 col = lerp(_DeepColor.rgb, lerp(_ColorA.rgb, _ColorB.rgb, n2), smoothstep(0.35, 0.95, swirl));
                col += filaments * lerp(_ColorB.rgb, _CoreColor.rgb, 0.35) * 0.9;

                // The core: a hot point the tunnel falls into.
                float core = exp(-r * 7.0);
                col += _CoreColor.rgb * core * _CoreStrength * (0.85 + 0.15 * sin(t * 2.0));

                // Two rings of runes turning against each other.
                float ringWidth = 0.13;
                float ring1 = (r - _RuneRadius) / ringWidth + 0.5;
                float ring2 = (r - _RuneRadius * 0.62) / (ringWidth * 0.8) + 0.5;
                float rune1 = SAMPLE_TEXTURE2D(_RuneTex, sampler_RuneTex, float2(a * 3.0 + t * 0.03, ring1)).r
                              * step(0.0, ring1) * step(ring1, 1.0);
                float rune2 = SAMPLE_TEXTURE2D(_RuneTex, sampler_RuneTex, float2(-a * 2.0 + t * 0.05 + 0.37, ring2)).r
                              * step(0.0, ring2) * step(ring2, 1.0);
                col += _RuneColor.rgb * (rune1 * _RuneStrength.x + rune2 * _RuneStrength.y) * (0.75 + 0.25 * sin(t * 2.0 + a * 12.0));

                // The rim, measured to the edge of the quad itself so it frames the doorway exactly.
                float2 e = min(input.uv, 1.0 - input.uv);
                float edge = min(e.x, e.y / max(_Aspect, 1e-3)) * 2.0;
                float rim = exp(-edge / max(_RimWidth, 1e-3));
                col = lerp(col, _RimColor.rgb, saturate(rim * 0.85));
                col += _RimColor.rgb * pow(rim, 3.0) * 0.6;

                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
