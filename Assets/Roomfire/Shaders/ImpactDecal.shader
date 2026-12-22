// Bullet marks on the real room and on the drones, from an atlas of carved height fields
// (tools/art/fx/decals.py; its shade() is this fragment, in numpy).
//
// A real wall is the camera's picture, already in the frame. So a mark never paints a wall colour: it keeps
// what is there, darker where the relief turns away from the light, cracks or is covered in soot, and adds
// only what the shot laid bare (plaster, chipped wood, bright steel):
//     frame = add + frame * keep        Blend One OneMinusSrcAlpha, 1 - keep in alpha
// (Blend One SrcAlpha with keep itself is the same sum, but in the pictures our tests draw with Mesa's
// software renderer that form was stored without its sRGB encoding: nearly black holes.)
// The crater is parallax: eight steps along the eye's ray through the depth map, then the light of the
// room on its normal, its own shadow, and less light the deeper it goes.
//
// One mesh holds every mark (ImpactDecals.cs), so what differs from mark to mark is in the vertices:
//   TEXCOORD0  xy place in the mark 0..1, zw the mark's corner in the atlas
//   TEXCOORD1  rgb what shows from under the surface (linear light), w depth / size
//   TEXCOORD2  rgb the light of the surface round it (linear), w how much of the mark is there
Shader "Roomfire/ImpactDecal"
{
    Properties
    {
        [NoScaleOffset] _MaskMap("Shows (R) Depth (G) Darkening (B) Tone (A)", 2D) = "black" {}
        [NoScaleOffset] [Normal] _BumpMap("Normal", 2D) = "bump" {}
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-50"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ImpactDecal"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha, Zero One
            ZWrite Off
            Offset -1, -1
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MaskMap); SAMPLER(sampler_MaskMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

            #define CELL 0.25      // of the atlas, 4 x 4 marks
            #define STEPS 8
            #define AMBIENT 0.55h  // of a room's light that comes from everywhere

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float4 uv : TEXCOORD0;
                float4 under : TEXCOORD1;
                float4 around : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 uv : TEXCOORD0;
                half4 under : TEXCOORD1;
                half4 around : TEXCOORD2;
                float3 viewTS : TEXCOORD3;
                half3 lightTS : TEXCOORD4;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 world = TransformObjectToWorld(v.positionOS);
                float3 n = TransformObjectToWorldNormal(v.normalOS);
                float3 t = TransformObjectToWorldDir(v.tangentOS.xyz);
                float3 b = cross(n, t) * v.tangentOS.w;
                float3 view = GetWorldSpaceViewDir(world);
                float3 light = _MainLightPosition.xyz;
                o.positionCS = TransformWorldToHClip(world);
                o.uv = v.uv;
                o.under = v.under;
                o.around = v.around;
                o.viewTS = float3(dot(view, t), dot(view, b), dot(view, n));
                o.lightTS = half3(dot(light, t), dot(light, b), dot(light, n));
                return o;
            }

            half4 Mask(float2 p, float2 corner, float2 dx, float2 dy)
            {
                return SAMPLE_TEXTURE2D_GRAD(_MaskMap, sampler_MaskMap, corner + clamp(p, 0.004, 0.996) * CELL, dx, dy);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 corner = i.uv.zw;
                float2 at = i.uv.xy * CELL;
                float2 dx = ddx(at), dy = ddy(at);
                float3 view = normalize(i.viewTS);
                float2 run = -view.xy / max(view.z, 0.35) * i.under.w; // across the mark, for the full depth

                // The eye's ray goes down through the depth map until it meets the bottom.
                float2 p = i.uv.xy;
                half was = Mask(p, corner, dx, dy).g;
                UNITY_BRANCH
                if (was > 0.004h)
                {
                    float before = 0.0, hit = 1.0;
                    [loop]
                    for (int k = 1; k <= STEPS; k++)
                    {
                        float now = k / (float)STEPS;
                        half depth = Mask(p + run * now, corner, dx, dy).g;
                        if (now >= depth)
                        {
                            float a = was - before, b = now - depth;
                            hit = before + (now - before) * a / max(a + b, 1e-4);
                            break;
                        }
                        before = now;
                        was = depth;
                    }
                    p += run * hit;
                }

                half4 m = Mask(p, corner, dx, dy);
                half shows = m.r, depth = m.g, dark = m.b, tone = m.a;
                half3 n = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_BumpMap, sampler_BumpMap, corner + clamp(p, 0.004, 0.996) * CELL, dx, dy));

                // The wall has its own light already; the relief only changes its share of it.
                half3 light = normalize(i.lightTS);
                half level = AMBIENT + (1.0h - AMBIENT) * max(light.z, 0.0h);
                half relief = (AMBIENT + (1.0h - AMBIENT) * saturate(dot(n, light))) / level;
                float2 towards = light.xy / max(light.z, 0.3h) * i.under.w * depth;
                half seen = saturate(1.0h - (depth * 0.65h - Mask(p + towards * 0.35, corner, dx, dy).g) * 7.0h);
                seen = min(seen, saturate(1.0h - (depth * 0.20h - Mask(p + towards * 0.80, corner, dx, dy).g) * 7.0h));
                relief *= AMBIENT + (1.0h - AMBIENT) * seen;
                half cavity = pow(clamp(1.0h - depth * 1.55h, 0.03h, 1.0h), 1.4h);

                half keep = relief * (1.0h - dark);
                half3 add = i.under.rgb * (tone * 2.0h * relief * cavity * shows)
                          + i.around.rgb * (clamp(keep - 1.0h, 0.0h, 0.6h) * (1.0h - shows));
                keep = saturate(keep) * (1.0h - shows);
                return half4(add, 1.0h - keep) * i.around.w;
            }
            ENDHLSL
        }
    }
}
