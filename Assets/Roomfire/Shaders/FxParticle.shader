// Dust, smoke, sparks and the Warden's bolt: billboards whose texture holds light in RGB and cover in A.
//
// The vertex colour is the light the puff scatters (ImpactFx takes it from the camera's picture), so nothing
// here is lit. Two frames of a sheet are mixed (vertex streams UV, UV2, AnimBlend), which makes 64 frames
// move like smoke for more than a second. _Glow 0 covers what is behind, 1 only adds light.
Shader "Roomfire/FxParticle"
{
    Properties
    {
        [NoScaleOffset] [MainTexture] _BaseMap("Light (RGB) Cover (A)", 2D) = "white" {}
        _Glow("Glow", Range(0.0, 1.0)) = 0.0
        _NearFade("Gone this close to the eye (m)", Float) = 0.12
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "FxParticle"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha, Zero One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                half _Glow;
                float _NearFade;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
                float blend : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
                half blend : TEXCOORD1;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 world = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(world);
                o.color = v.color;
                o.color.a *= saturate((distance(world, GetCameraPositionWS()) - _NearFade) * 4.0);
                o.uv = v.uv;
                o.blend = v.blend;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half4 t = lerp(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv.xy),
                               SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv.zw), i.blend);
                // Squared, or the cloud ends in a crisp outline like cotton wool. What glows stays as drawn.
                half cover = t.a * lerp(t.a, 1.0h, saturate(_Glow * 4.0h)) * i.color.a;
                return half4(t.rgb * i.color.rgb * cover, cover * (1.0h - _Glow));
            }
            ENDHLSL
        }
    }
}
