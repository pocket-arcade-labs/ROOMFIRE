// ROOMFIRE clip compositor.
// Pass 0: crop the source to 9:16, blur the faces of players who declined clip consent, add the
//         optional overlay (clean-HUD crosshair) and composite the watermark. Every exported frame goes
//         through this pass, so neither the blur nor the watermark can be skipped.
// Pass 1: convert the RGBA composite to NV12 (BT.709, video range) laid out as one R8 texture of
//         W x (H * 3/2): rows [0, H) are luma, rows [H, 1.5H) are interleaved CbCr. Row 0 = top of image.
Shader "Hidden/Roomfire/ClipComposite"
{
    Properties
    {
        _MainTex ("Source", 2D) = "black" {}
        _Watermark ("Watermark", 2D) = "black" {}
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
        sampler2D _Overlay;
        float _OverlayOn;

        struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
        v2f vert(appdata_img v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord; return o; }
        ENDCG

        Pass // 0: crop + watermark
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            fixed4 frag(v2f i) : SV_Target
            {
                float2 suv = i.uv * _CropScaleOffset.xy + _CropScaleOffset.zw;
                if (_SourceFlipY > 0.5) suv.y = 1.0 - suv.y;
                float3 c = tex2D(_MainTex, suv).rgb;

                // Rects are in top-left space; i.uv.y = 1 is the top row.
                float2 top = float2(i.uv.x, 1.0 - i.uv.y);

                // Consent blur: a wide 7x7 box over the face region, strong enough that nobody is recognisable.
                for (int b = 0; b < 8; b++)
                {
                    if (b >= _BlurCount) break;
                    float4 r = _BlurRects[b];
                    float2 q = (top - r.xy) / r.zw;
                    if (all(q >= 0.0) && all(q <= 1.0))
                    {
                        float2 step = r.zw * _CropScaleOffset.xy * 0.12;
                        step.y = _SourceFlipY > 0.5 ? -step.y : step.y;
                        float3 acc = 0;
                        for (int y = -3; y <= 3; y++)
                            for (int x = -3; x <= 3; x++)
                                acc += tex2Dlod(_MainTex, float4(suv + float2(x, y) * step, 0, 0)).rgb;
                        c = acc / 49.0;
                    }
                }

                if (_OverlayOn > 0.5)
                {
                    float4 o = tex2D(_Overlay, i.uv);
                    c = lerp(c, o.rgb, o.a);
                }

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
                return tex2D(_MainTex, uv).rgb;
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
                    float3 rgb = SampleTop(px + 0.5);
                    return LumaVideo(saturate(rgb));
                }
                float r = px.y - H;              // chroma row: image rows 2r, 2r+1
                float bx = floor(px.x * 0.5) * 2.0; // chroma block column
                float2 centre = float2(bx + 1.0, r * 2.0 + 1.0); // shared corner of the 2x2 block
                float3 rgb = saturate(SampleTop(centre));        // bilinear = 2x2 average
                return fmod(px.x, 2.0) < 1.0 ? CbVideo(rgb) : CrVideo(rgb);
            }
            ENDCG
        }
    }
}
