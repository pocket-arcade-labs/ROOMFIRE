// ROOMFIRE clip compositor.
// Pass 0: crop the source to the output's shape, blur the faces it is given (the player's choice before
//         sharing), draw the crosshair where the source has no HUD, and composite the watermark. Every
//         exported frame goes through this pass, so the watermark cannot be skipped.
// Pass 1: convert the RGBA composite to NV12 (BT.709, video range) laid out as one R8 texture of
//         W x (H * 3/2): rows [0, H) are luma, rows [H, 1.5H) are interleaved CbCr. Row 0 = top of image.
//         It reads the composite as linear light, and a video holds what a screen's bytes hold: encoded.
// Pass 2: the crop alone, for copies of a frame.
// Pass 3: the way back from pass 1, for a picture that was read from a video: its luma and its CbCr as two textures
//         with the top row first, into the colours of the screen.
Shader "Hidden/Roomfire/ClipComposite"
{
    Properties
    {
        _MainTex ("Source", 2D) = "black" {}
        _Watermark ("Watermark", 2D) = "black" {}
        _Chroma ("CbCr of a video's picture", 2D) = "gray" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float4 _MainTex_TexelSize;
        sampler2D _Watermark;
        float4 _CropScaleOffset;   // xy scale, zw offset applied to output uv to get source uv
        float4 _WatermarkRect;     // x, y (top-left origin, 0..1), w, h
        float _WatermarkAlpha;
        float _SourceFlipY;
        float4 _OutSize;           // W, H, 1/W, 1/H of the RGBA composite
        float4 _BlurRects[8];      // x, y (top-left origin, 0..1 of output), w, h
        int _BlurCount;
        sampler2D _Soft;           // the cropped frame at a quarter of its size, with mips
        float4 _SoftSize;          // W, H, 1/W, 1/H of its largest level
        float4 _Crosshair;         // from its middle to its ticks in units of the HUD (below 0: none), the source's width by
                                   // its height, a unit of the HUD in heights of the source, how bright the hit mark is

        struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
        v2f vert(appdata_img v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord; return o; }

        float3 Cropped(float2 uv)
        {
            float2 suv = uv * _CropScaleOffset.xy + _CropScaleOffset.zw;
            float2 inside = step(abs(suv - 0.5), 0.5); // black beside a source that is shown whole
            if (_SourceFlipY > 0.5) suv.y = 1.0 - suv.y;
            return tex2D(_MainTex, suv).rgb * (inside.x * inside.y);
        }

        // Four ticks along the axes of p, from and to so far from the middle, wide to each side; soft over a pixel.
        float Ticks(float2 p, float pixel, float from, float to, float wide)
        {
            float along = max(abs(p.x), abs(p.y)), across = min(abs(p.x), abs(p.y));
            float3 inside = saturate(float3(along - from, to - along, wide - across) / pixel + 0.5);
            return inside.x * inside.y * inside.z;
        }

        // The HUD's crosshair and its hit mark, in its units and colours (Crosshair in UI/VectorElements.cs), the colours
        // in linear light. The source is cropped round its middle, which is where the shot goes.
        float3 WithCrosshair(float3 c, float2 uv)
        {
            const float3 ink = float3(0.888, 0.879, 0.838);
            float2 p = (uv - 0.5) * _CropScaleOffset.xy * float2(_Crosshair.y, 1.0) / _Crosshair.z;
            float2 q = float2(p.x + p.y, p.x - p.y) * 0.70711;
            float pixel = _CropScaleOffset.y * _OutSize.w / _Crosshair.z;
            float from = _Crosshair.x, to = from + 14.0, hit = _Crosshair.w;
            c *= 1.0 - 0.83 * Ticks(p, pixel, from, to, 2.5);
            c = lerp(c, ink, 0.95 * Ticks(p, pixel, from, to, 1.25));
            c *= 1.0 - 0.83 * hit * Ticks(q, pixel, 8.0, 20.0, 3.0);
            return lerp(c, 1.0, hit * Ticks(q, pixel, 8.0, 20.0, 1.5));
        }
        ENDCG

        Pass // 0: crop, faces, crosshair, watermark
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            fixed4 frag(v2f i) : SV_Target
            {
                float3 c = Cropped(i.uv);

                // Rects are in top-left space; i.uv.y = 1 is the top row.
                float2 top = float2(i.uv.x, 1.0 - i.uv.y);

                // A face's cover is an ellipse in its box, whole to 0.8 of its radius (FaceTracks.Solid) and soft
                // from there. Its cells are a sixth of the face and each takes in its neighbours, so eyes and
                // mouth run into one tone and nobody can be told by them.
                for (int b = 0; b < 8; b++)
                {
                    if (b >= _BlurCount) break;
                    float4 r = _BlurRects[b];
                    float cover = 1.0 - smoothstep(0.8, 1.0, length((top - r.xy) / r.zw * 2.0 - 1.0));
                    if (cover <= 0.0) continue;
                    float cell = max(1.0, max(r.z * _SoftSize.x, r.w * _SoftSize.y) / 10.0);
                    float4 acc = 0;
                    for (int y = -2; y <= 2; y++)
                        for (int x = -2; x <= 2; x++)
                        {
                            float weight = exp(-0.3 * (x * x + y * y));
                            acc += float4(tex2Dlod(_Soft, float4(i.uv + float2(x, y) * cell * _SoftSize.zw, 0, log2(cell))).rgb, 1.0) * weight;
                        }
                    c = lerp(c, acc.rgb / acc.a, cover);
                }

                if (_Crosshair.x >= 0.0) c = WithCrosshair(c, i.uv);

                float2 w = (top - _WatermarkRect.xy) / _WatermarkRect.zw;
                if (all(w >= 0.0) && all(w <= 1.0))
                {
                    float4 m = tex2D(_Watermark, float2(w.x, 1.0 - w.y));
                    c = lerp(c, m.rgb, m.a * _WatermarkAlpha);
                }
                return fixed4(c, 1.0);
            }
            ENDCG
        }

        Pass // 1: RGBA -> NV12
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            float3 SampleTop(float2 pixelTopLeft)
            {
                // pixel coords with origin at the top-left of the composite
                float2 uv = float2(pixelTopLeft.x * _OutSize.z, 1.0 - pixelTopLeft.y * _OutSize.w);
                float3 c = saturate(tex2D(_MainTex, uv).rgb);
                #ifndef UNITY_COLORSPACE_GAMMA
                c = float3(LinearToGammaSpaceExact(c.r), LinearToGammaSpaceExact(c.g), LinearToGammaSpaceExact(c.b));
                #endif
                return c;
            }

            float LumaVideo(float3 rgb) { return (16.0 + 219.0 * dot(rgb, float3(0.2126, 0.7152, 0.0722))) / 255.0; }
            float CbVideo(float3 rgb) { return (128.0 + 224.0 * dot(rgb, float3(-0.1146, -0.3854, 0.5))) / 255.0; }
            float CrVideo(float3 rgb) { return (128.0 + 224.0 * dot(rgb, float3(0.5, -0.4542, -0.0458))) / 255.0; }

            float frag(v2f i) : SV_Target
            {
                float W = _OutSize.x, H = _OutSize.y;
                // i.uv.y = 0 is texel row 0 of the R8 target; readback row 0 = texel row 0.
                float2 px = floor(float2(i.uv.x * W, i.uv.y * H * 1.5));
                if (px.y < H)
                {
                    return LumaVideo(SampleTop(px + 0.5));
                }
                float r = px.y - H;              // chroma row: image rows 2r, 2r+1
                float bx = floor(px.x * 0.5) * 2.0; // chroma block column
                float2 centre = float2(bx + 1.0, r * 2.0 + 1.0); // shared corner of the 2x2 block
                float3 rgb = SampleTop(centre);                  // bilinear = 2x2 average
                return fmod(px.x, 2.0) < 1.0 ? CbVideo(rgb) : CrVideo(rgb);
            }
            ENDCG
        }

        Pass // 2: crop
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            fixed4 frag(v2f i) : SV_Target { return fixed4(Cropped(i.uv), 1.0); }
            ENDCG
        }

        Pass // 3: NV12 -> RGBA
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            sampler2D _Chroma;
            fixed4 frag(v2f i) : SV_Target
            {
                float2 top = float2(i.uv.x, 1.0 - i.uv.y);
                float y = (tex2D(_MainTex, top).r * 255.0 - 16.0) / 219.0;
                float2 c = (tex2D(_Chroma, top).rg * 255.0 - 128.0) / 224.0;
                float3 rgb = saturate(float3(y + 1.5748 * c.y, y - 0.1873 * c.x - 0.4681 * c.y, y + 1.8556 * c.x));
                #ifndef UNITY_COLORSPACE_GAMMA
                rgb = float3(GammaToLinearSpaceExact(rgb.r), GammaToLinearSpaceExact(rgb.g), GammaToLinearSpaceExact(rgb.b));
                #endif
                return fixed4(rgb, 1.0);
            }
            ENDCG
        }
    }
}
