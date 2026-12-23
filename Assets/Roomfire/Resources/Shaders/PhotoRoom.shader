// The photographed room of the browser version (DECISIONS 168): a panorama on the inside of a box, each point in the
// colour that the lens saw in its direction. Drawn like the camera's picture on a phone: first and without depth, so
// that a drone can break a hole in it (BreachMask.shader). The picture has no smaller copies, so its seam never shows.
Shader "Roomfire/PhotoRoom"
{
    Properties
    {
        [NoScaleOffset] _Panorama ("Panorama", 2D) = "black" {}
        _Lens ("Where the lens stood (world)", Vector) = (0, 1.35, 0, 0)
        _Ahead ("Column that looks along +z (0-1)", Float) = 0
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
            Name "PhotoRoom"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_Panorama);
            SAMPLER(sampler_Panorama);

            CBUFFER_START(UnityPerMaterial)
                float4 _Lens;
                float _Ahead;
            CBUFFER_END

            struct Seen
            {
                float4 positionCS : SV_POSITION;
                float3 way : TEXCOORD0;
            };

            Seen Vert(float3 positionOS : POSITION)
            {
                Seen o;
                float3 world = TransformObjectToWorld(positionOS);
                o.positionCS = TransformWorldToHClip(world);
                o.way = world - _Lens.xyz;
                return o;
            }

            half4 Frag(Seen i) : SV_Target
            {
                float3 way = normalize(i.way);
                float2 uv = float2(atan2(way.x, way.z) * 0.15915494 + _Ahead, asin(clamp(way.y, -1.0, 1.0)) * 0.31830989 + 0.5);
                return half4(SAMPLE_TEXTURE2D_LOD(_Panorama, sampler_Panorama, uv, 0).rgb, 1.0h);
            }
            ENDHLSL
        }
    }
}
