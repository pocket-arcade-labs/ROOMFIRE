// The picture of the phone's own camera in the browser version (DECISIONS 218), over the whole view: first and without
// depth, as the app's camera picture is drawn, so that a drone can break a hole in it (BreachMask.shader). The page puts it
// into the texture as the browser has it, in plain bytes and with its top row first; _Turned says how it lies on the
// screen, which may be turned by a quarter against it, and how much of it is cut off.
Shader "Roomfire/PagePicture"
{
    Properties
    {
        [NoScaleOffset] _Picture ("Picture", 2D) = "black" {}
        _Turned ("From the screen's half widths to the picture (2 x 2)", Vector) = (0.5, 0, 0, -0.5)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Background"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "PagePicture"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite Off
            ZTest Always

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            TEXTURE2D(_Picture);
            SAMPLER(sampler_Picture);

            CBUFFER_START(UnityPerMaterial)
                float4 _Turned;
            CBUFFER_END

            struct Seen
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            // The mesh is the screen itself, from -1 to 1: put before the lens there, whichever way up the target is.
            Seen Vert(float3 positionOS : POSITION)
            {
                Seen o;
                float2 at = positionOS.xy;
                float4x4 lens = UNITY_MATRIX_P;
                o.positionCS = mul(lens, float4(at.x / lens._m00, at.y / abs(lens._m11), -1.0, 1.0));
                o.uv = 0.5 + float2(dot(_Turned.xy, at), dot(_Turned.zw, at));
                return o;
            }

            half4 Frag(Seen i) : SV_Target
            {
                half3 c = SAMPLE_TEXTURE2D_LOD(_Picture, sampler_Picture, i.uv, 0).rgb;
                return half4(SRGBToLinear(c), 1.0h);
            }
            ENDHLSL
        }
    }
}
