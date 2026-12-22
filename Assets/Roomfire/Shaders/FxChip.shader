// Chips of plaster, wood and armour, drawn as mesh particles (streams Position, Normal, Color, UV).
//
// The vertex colour is the chip's own colour in the light of the room, taken from the camera's picture, so
// only the light's direction is added here. The mesh's UV.x is the shade of each face: a chip is paint on
// one side and broken material on the others.
Shader "Roomfire/FxChip"
{
    Properties
    {
        _Gloss("Gloss", Range(0.0, 2.0)) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "FxChip"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _Gloss;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 color : COLOR;
            };

            // Flat faces a few pixels wide: the light is worked out at the corners.
            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 world = TransformObjectToWorld(v.positionOS);
                half3 n = normalize(TransformObjectToWorldNormal(v.normalOS));
                half3 light = _MainLightPosition.xyz;
                half3 view = normalize(GetWorldSpaceViewDir(world));
                half shade = 0.48h + 0.26h * (n.y * 0.5h + 0.5h) + 0.80h * saturate(dot(n, light));
                half shine = pow(saturate(dot(n, normalize(light + view))), 24.0h) * _Gloss;
                o.positionCS = TransformWorldToHClip(world);
                o.color = v.color.rgb * v.uv.x * shade + shine;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                return half4(i.color, 1.0h);
            }
            ENDHLSL
        }
    }
}
