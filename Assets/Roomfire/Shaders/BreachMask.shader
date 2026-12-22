// What makes a hole in a wall that is only a picture (DECISIONS 140):
//   the opening   takes the picture away where the hole is seen: dark, and marked
//                 in bit 1 of the stencil                                           (WallBreach "Opening")
//   the wall      everywhere else writes the wall's depth and no colour, so
//                 nothing behind it shows through: no drone on its way out          (WallBreach "Wall")
// Openings go first (queue Background+10), then walls (+11), so holes in one wall do not hide each other. The
// camera's picture is drawn before both and writes no depth (ArRig asks for it before the opaques).
Shader "Roomfire/BreachMask"
{
    Properties
    {
        [Enum(UnityEngine.Rendering.CompareFunction)] _Where("Where", Float) = 8
        [Enum(UnityEngine.Rendering.StencilOp)] _Mark("Mark", Float) = 2
        [Enum(UnityEngine.Rendering.CompareFunction)] _Test("Depth test", Float) = 8
        [Enum(Off, 0, On, 1)] _Depth("Writes depth", Float) = 0
        [Enum(None, 0, All, 15)] _Dark("Writes darkness", Float) = 0
        // Set per hole by WallBreach: how much of the opening is there, in the same grain as what is in it.
        _There("There", Range(0.0, 1.0)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Background+10"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "BreachMask"
            Tags { "LightMode" = "UniversalForward" }
            ColorMask [_Dark]
            Cull Off
            ZWrite [_Depth]
            ZTest [_Test]
            Stencil { Ref 1 ReadMask 1 WriteMask 1 Comp [_Where] Pass [_Mark] }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Where, _Mark, _Test, _Depth, _Dark;
                half _There;
            CBUFFER_END

            float4 Vert(float3 positionOS : POSITION) : SV_POSITION { return TransformObjectToHClip(positionOS); }

            half4 Frag(float4 pixel : SV_POSITION) : SV_Target
            {
                clip(_There - frac(52.9829189 * frac(dot(pixel.xy, float2(0.06711056, 0.00583715)))) * 0.998 - 0.001); // Breach.shader's Grain
                return half4(0.0h, 0.0h, 0.0h, 1.0h);
            }
            ENDHLSL
        }
    }
}
