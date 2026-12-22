// The hole a drone knocks through the player's own wall or floor (tools/art/fx/breach.py, DECISIONS 140), and
// the pieces that fly out of it.
//
// The wall round it is the camera's picture, so this takes the room's light from that picture too: _RoomPlaster
// is broken plaster in it and _RoomWhite something white, both linear (ImpactFx sets them for all). The hole is
// lit as a hole: daylight from the main light only where it comes in through the opening, the room's own light
// less the deeper it goes, so a drone comes out of the dark.
//
// What lies behind the wall is drawn only where the opening is seen (BreachMask sets that bit of the stencil);
// the pieces in the room have a material of their own with _Inside = Always.
Shader "Roomfire/Breach"
{
    Properties
    {
        [NoScaleOffset] [MainTexture] _BaseMap("Colour (RGB) Plaster (A)", 2D) = "white" {}
        [NoScaleOffset] _SurfaceMap("Normal (RG) Occlusion (B)", 2D) = "gray" {}
        [Enum(UnityEngine.Rendering.CompareFunction)] _Inside("Seen where the opening is", Float) = 8
        // Set per hole by WallBreach: half its width and height (m), 1 = there is a hole; how much of it is there.
        _Hole("Hole", Vector) = (1, 1, 0, 0)
        _There("There", Range(0.0, 1.0)) = 1.0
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
            Name "Breach"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            Stencil { Ref 1 ReadMask 1 Comp [_Inside] }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_SurfaceMap); SAMPLER(sampler_SurfaceMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _Hole;
                half _There;
                float _Inside;
            CBUFFER_END

            half4 _RoomPlaster;
            half _RoomWhite;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 local : TEXCOORD1;
                half3 normal : TEXCOORD2;
                half4 tangent : TEXCOORD3;
                half3 light : TEXCOORD4;   // the way to the main light, in the hole's own space
            };

            /// Even over any few pixels: Jimenez's interleaved gradient noise.
            float Grain(float2 pixel) { return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715)))); }

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS);
                o.uv = v.uv;
                o.local = v.positionOS;
                o.normal = TransformObjectToWorldNormal(v.normalOS);
                o.tangent = half4(TransformObjectToWorldDir(v.tangentOS.xyz), v.tangentOS.w * GetOddNegativeScale());
                o.light = TransformWorldToObjectDir(_MainLightPosition.xyz);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                // It goes in a fine grain, not see-through: a drone that is still inside is never in the wrong order.
                clip(_There - Grain(i.positionCS.xy) * 0.998 - 0.001);

                half4 colour = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half3 surface = SAMPLE_TEXTURE2D(_SurfaceMap, sampler_SurfaceMap, i.uv).rgb;
                half2 t = surface.rg * 2.0h - 1.0h;
                half3 n0 = normalize(i.normal);
                half3 n = normalize(t.x * i.tangent.xyz + t.y * (cross(n0, i.tangent.xyz) * i.tangent.w)
                                    + sqrt(saturate(1.0h - dot(t, t))) * n0);
                half occlusion = surface.b;

                // How far behind the wall, 0 in front of it and for a piece on its own (+z is the room).
                float deep = max(-i.local.z, 0.0) * _Hole.z;
                half inside = saturate(deep * 30.0);

                // The main light reaches in only through the opening; its edge gets softer with the distance.
                half3 l = i.light;
                float2 past = abs(i.local.xy + l.xy * (deep / max(l.z, 0.08))) - _Hole.xy;
                half through = saturate(0.5 - max(past.x, past.y) / (0.012 + deep * 0.35)) * saturate(l.z * 8.0h);
                half direct = saturate(dot(n, _MainLightPosition.xyz)) * lerp(1.0h, through, inside) * lerp(1.0h, occlusion, 0.5h);

                // The room's light comes in from the front, and less of the room is seen from further back.
                half3 out_ = TransformObjectToWorldDir(float3(0.0, 0.0, 1.0));
                float away = deep / max(min(_Hole.x, _Hole.y), 0.05);
                half room = 0.48h + 0.26h * (n.y * 0.5h + 0.5h);
                half held = (0.35h + 0.65h * saturate(dot(n, out_) * 0.5h + 0.5h)) / (1.0 + away * away * 1.6);
                half ambient = lerp(room, held * 0.72h, inside) * occlusion;

                half grey = dot(colour.rgb, half3(0.2126h, 0.7152h, 0.0722h));
                half3 paint = lerp(colour.rgb * _RoomWhite, _RoomPlaster.rgb * (grey * 1.28h), colour.a);
                return half4(paint * (ambient + 0.80h * direct), 1.0h);
            }
            ENDHLSL
        }
    }
}
