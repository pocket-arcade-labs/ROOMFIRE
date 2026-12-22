// Cracks that run through the player's wall before a drone breaks out of it, and stay round the hole
// (tools/art/fx/breach.py, DECISIONS 140). Ribbons in the wall's plane; they only darken the camera's picture.
//
// TEXCOORD0  x across the ribbon -1..1, y when it has grown that far (0 first, 1 last)
// TEXCOORD1  the way from the ribbon's middle to this edge, metres, in the wall's plane
// A crack is a millimetre or two wide, less than a pixel across the room: it is drawn a pixel wide and as much
// fainter, so it neither flickers nor breaks up.
Shader "Roomfire/BreachCracks"
{
    Properties
    {
        // Set per hole by WallBreach.
        _Grown("Grown", Range(0.0, 1.05)) = 1.0
        _There("There", Range(0.0, 1.0)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-51"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "BreachCracks"
            Tags { "LightMode" = "UniversalForward" }
            Blend DstColor Zero, Zero One
            ZWrite Off
            Offset -1, -1
            Cull Off
            // Once the hole is open there is no wall left inside it to be cracked.
            Stencil { Ref 1 ReadMask 1 Comp NotEqual }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _Grown, _There;
            CBUFFER_END

            #define THINNEST 0.75   // half a ribbon's width in pixels, at least
            #define DARKEST 0.90h

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float2 side : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 crack : TEXCOORD0;   // across, how dark, how far past its growing end
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 middle = v.positionOS - float3(v.side, 0.0);
                float4 clip_ = TransformObjectToHClip(middle);
                float pixel = 2.0 * clip_.w / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y);
                // It opens as it grows: a hair at its end, its full width a little behind.
                float width = max(length(v.side), 1e-5);
                float now = width * saturate((_Grown - v.uv.y) * 6.0);
                float drawn = max(now, pixel * THINNEST);
                o.positionCS = TransformObjectToHClip(middle + float3(v.side / width * drawn, 0.0));
                o.crack = half3(v.uv.x, saturate(now / drawn), v.uv.y);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half across = abs(i.crack.x);
                half dark = DARKEST * saturate((1.0h - across) * 2.2h) * i.crack.y * _There * step(i.crack.z, _Grown);
                return half4((1.0h - dark).xxx, 1.0h);
            }
            ENDHLSL
        }
    }
}
