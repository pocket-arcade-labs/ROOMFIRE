// ROOMFIRE first-person weapon shader (URP 17, Unity 6).
//
// Takes the URP Lit inputs unchanged (_BaseMap, _BaseColor, _MetallicGlossMap with metallic in R and
// smoothness in A, _Smoothness, _BumpMap, _BumpScale, _OcclusionMap, _OcclusionStrength), so a weapon
// material can be switched to "Universal Render Pipeline/Lit" and back without losing anything. That
// switch is the fallback: RuntimeMaterials swaps to Lit when the custom shader is turned off in
// GameConfig or is not supported on the device, and FallBack below does the same if no SubShader runs.
//
// On top of URP's own BRDF (GGX direct specular, the same reflection probe blending) it adds these,
// all on the virtual object only, never on the camera frame:
//   1. Geometric specular anti-aliasing (DECISIONS 119, in place of the 0.7 smoothness cap of
//      DECISIONS 63): the screen-space change of the shading normal (geometry, normal map and detail)
//      widens the GGX lobe, alpha^2 += min(2 * _SpecularAAVariance * (|ddx N|^2 + |ddy N|^2),
//      _SpecularAAThreshold^2) (Kaplanyan et al. 2016, Tokuyoshi 2019; HDRP's NormalFiltering), so
//      highlights on thin rails, edges and sub-pixel detail stop sparkling while flat smooth faces
//      keep their sheen. _SmoothnessMax (default 1, no cap) is left only as a guard for the v1 maps,
//      whose uncovered gutters hold smoothness 1.0 that mips bleed into island edges (ProjectSetup
//      sets 0.7 there; no covered texel of a v1 map reaches it).
//   2. Soft highlight shoulder on the specular sum: identity up to _HighlightKnee, then an exponential
//      roll-off towards 1.0, so hot spots roll off instead of clipping (HDR and tone mapping are off).
//   3. Thin rim: (1 - N.V)^_RimPower on the geometric normal, lit by the ambient probe at that normal,
//      so the silhouette separates from the camera feed in the room's own light colour.
//   4. Grain that strengthens as the room darkens (_RoomfireDarkness, written by ArLightEstimator),
//      added in an approximate gamma-2 space so it reads like the camera's own sensor noise.
//   5. Environment reflection that keeps dark rough parts dark at grazing angles (DECISIONS 67):
//      Karis' fitted environment BRDF in place of URP's lerp(F0, grazing, (1 - N.V)^4), which
//      doubles a rough surface's reflectance near the edge; Lagarde's specular occlusion from the
//      occlusion map, N.V and roughness; a horizon fade for reflections that a normal map tilts under
//      the geometric surface; and the light estimate's colour on the generated fallback interior
//      (_RoomfireReflectionTint, written by ArLightEstimator; white once AR probes of the room exist).
//   6. Sky occlusion of the held weapon (DECISIONS 72): the player's head, arms and body hang over a
//      first-person weapon and hide much of the upper hemisphere and the overhead light. The ambient
//      probe is scaled by lerp(1, _SkyOcclusion, saturate(N.y)) and the main light by
//      lerp(1, _OverheadOcclusion, saturate(L.y)), so up-facing parts are lit less from above while
//      side and down faces keep the room's light. Additional lights (the muzzle flash) are left as they are.
//   7. Tiling detail normals on every quality tier (DECISIONS 119): one Texture2DArray sample
//      (_DetailNormalArray: grain, stipple, grit, tools/art/texture/detail_normals.py) whose slice is
//      the detail class, round(MetallicSmoothness.B * 3) on the v2 maps (_DetailMaskFromMap = 1;
//      compose.py writes 0 none, 1/3 grain, 2/3 stipple, 1 grit) or the material's _DetailClass on
//      maps whose B holds something else. Each class has its own strength (_DetailStrengths), class 0
//      none; the sample is taken every pixel (no branch), blended onto the map's normal by RNM.
//      Only when the material has the array (_ROOMFIRE_DETAIL) and a normal map (tangents).
// ROOMFIRE_TIER_HIGH (the global quality-tier keyword RuntimeMaterials sets) no longer changes this
// shader: the detail it gated now runs on every tier, so the tier variant is gone.
//
// docs/DECISIONS.md entries 63 and 67 write the full model out as formulas.
Shader "Roomfire/Weapon"
{
    Properties
    {
        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        _Cutoff("Alpha Cutoff (unused, Lit compatibility)", Range(0.0, 1.0)) = 0.5

        _Smoothness("Smoothness (x map alpha)", Range(0.0, 1.0)) = 1.0
        _SmoothnessTextureChannel("Smoothness texture channel (Lit compatibility)", Float) = 0
        _Metallic("Metallic (without map)", Range(0.0, 1.0)) = 0.0
        _MetallicGlossMap("Metallic (R) Smoothness (A)", 2D) = "white" {}

        _BumpScale("Normal Scale", Float) = 1.0
        [Normal] _BumpMap("Normal Map", 2D) = "bump" {}

        _OcclusionStrength("Occlusion Strength", Range(0.0, 1.0)) = 1.0
        _OcclusionMap("Occlusion (G)", 2D) = "white" {}

        [NoScaleOffset] _DetailNormalArray("Detail Normals (array: grain, stipple, grit)", 2DArray) = "" {}
        _DetailNormalMapScale("Detail Normal Scale (all classes)", Range(0.0, 2.0)) = 1.0
        _DetailStrengths("Detail Strength per class (x grain, y stipple, z grit)", Vector) = (0.07, 0.12, 0.15, 0)
        _DetailTiling("Detail Tiling (repeats per UV unit)", Float) = 90.0
        _DetailClass("Detail Class without a mask (0 none, 1 grain, 2 stipple, 3 grit)", Range(0.0, 3.0)) = 1.0
        _DetailMaskFromMap("Detail Class from MetallicSmoothness.B (v2 maps)", Range(0.0, 1.0)) = 0.0

        [Header(ROOMFIRE look)]
        _SmoothnessMax("Smoothness Cap (v1 maps' gutter guard)", Range(0.0, 1.0)) = 1.0
        _SpecularAAVariance("Specular AA Screen-space Variance", Range(0.0, 1.0)) = 0.15
        _SpecularAAThreshold("Specular AA Threshold", Range(0.0, 1.0)) = 0.2
        _HighlightKnee("Highlight Shoulder Knee", Range(0.2, 0.95)) = 0.55
        _RimColor("Rim Colour", Color) = (1,1,1,1)
        _RimStrength("Rim Strength", Range(0.0, 2.0)) = 0.25
        _RimPower("Rim Power (higher is thinner)", Range(1.0, 10.0)) = 8.0
        _GrainBright("Grain in a bright room", Range(0.0, 0.1)) = 0.008
        _GrainDark("Grain in a dark room", Range(0.0, 0.1)) = 0.035
        _SkyOcclusion("Sky Occlusion (ambient facing up)", Range(0.0, 1.0)) = 0.4
        _OverheadOcclusion("Overhead Occlusion (main light from above)", Range(0.0, 1.0)) = 0.25

        // Lit state the editor and the fallback expect; this shader is opaque only.
        [HideInInspector] _Surface("__surface", Float) = 0.0
        [HideInInspector] _Cull("__cull", Float) = 2.0
        [HideInInspector] _WorkflowMode("WorkflowMode", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
            "IgnoreProjector" = "True"
        }
        LOD 300

        // Shared by every pass: one UnityPerMaterial layout, so the SRP Batcher accepts the shader.
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _RimColor;
            half _Cutoff;
            half _Smoothness;
            half _SmoothnessTextureChannel;
            half _Metallic;
            half _BumpScale;
            half _OcclusionStrength;
            half4 _DetailStrengths;
            half _DetailNormalMapScale;
            float _DetailTiling;
            half _DetailClass;
            half _DetailMaskFromMap;
            half _SmoothnessMax;
            half _SpecularAAVariance;
            half _SpecularAAThreshold;
            half _HighlightKnee;
            half _RimStrength;
            half _RimPower;
            half _GrainBright;
            half _GrainDark;
            half _SkyOcclusion;
            half _OverheadOcclusion;
            half _Surface;
            half _Cull;
            half _WorkflowMode;
        CBUFFER_END

        // Declares _BaseMap, _BumpMap, _EmissionMap, SampleAlbedoAlpha, SampleNormal and Alpha.
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex WeaponVertex
            #pragma fragment WeaponFragment

            // Material
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP
            #pragma shader_feature_local_fragment _OCCLUSIONMAP
            #pragma shader_feature_local_fragment _ROOMFIRE_DETAIL

            // URP lighting, as Lit declares it for the Forward and Forward+ paths
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"

            TEXTURE2D(_MetallicGlossMap);   SAMPLER(sampler_MetallicGlossMap);
            TEXTURE2D(_OcclusionMap);       SAMPLER(sampler_OcclusionMap);
            TEXTURE2D_ARRAY(_DetailNormalArray); SAMPLER(sampler_DetailNormalArray);

            // 0 in a well-lit room, 1 in a dark one. Global, written by ArLightEstimator; 0 when unset.
            half _RoomfireDarkness;
            // Colour of the fallback reflection (rgb) and whether it was written (w = 1). Global,
            // written by ArLightEstimator; unset (all 0) means white, so the shader never goes black.
            half4 _RoomfireReflectionTint;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 texcoord   : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float2 uv          : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                float3 normalWS    : TEXCOORD2;
            #if defined(_NORMALMAP)
                half4 tangentWS    : TEXCOORD3;    // xyz tangent, w sign
            #endif
            #ifdef _ADDITIONAL_LIGHTS_VERTEX
                half3 vertexLight  : TEXCOORD4;
            #endif
            #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                float4 shadowCoord : TEXCOORD5;
            #endif
                half3 vertexSH     : TEXCOORD6;
                float4 positionCS  : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings WeaponVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);

                output.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
                output.positionWS = vertexInput.positionWS;
                output.normalWS = normalInput.normalWS;
            #if defined(_NORMALMAP)
                real sign = input.tangentOS.w * GetOddNegativeScale();
                output.tangentWS = half4(normalInput.tangentWS.xyz, sign);
            #endif
            #ifdef _ADDITIONAL_LIGHTS_VERTEX
                output.vertexLight = VertexLighting(vertexInput.positionWS, normalInput.normalWS);
            #endif
            #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                output.shadowCoord = GetShadowCoord(vertexInput);
            #endif
                output.vertexSH = SampleSHVertex(normalInput.normalWS);
                output.positionCS = vertexInput.positionCS;
                return output;
            }

            // Identity up to the knee k, then k + (1 - k)(1 - e^(-(x - k)/(1 - k))): C1-continuous, tends to 1.
            half3 HighlightShoulder(half3 x, half k)
            {
                half range = max(half(1.0) - k, half(0.01));
                half3 over = max(x - k, half3(0.0, 0.0, 0.0));
                return min(x, k) + range * (half3(1.0, 1.0, 1.0) - exp(-over / range));
            }

            // Karis' analytic fit of the split-sum environment BRDF (Unreal's EnvBRDFApprox, "Physically
            // Based Shading on Mobile", 2014). Unlike URP's lerp(F0, grazing, (1 - N.V)^4) / (r2 + 1) it
            // keeps a rough surface's grazing reflectance low (perceptual roughness 0.55, N.V 0.05: 0.12
            // against URP's 0.37 for F0 0.04), which is what kept dark tops from going chalky.
            half3 EnvironmentBRDFApprox(half3 f0, half perceptualRoughness, half NoV)
            {
                const half4 c0 = half4(-1.0, -0.0275, -0.572, 0.022);
                const half4 c1 = half4(1.0, 0.0425, 1.04, -0.04);
                half4 r = perceptualRoughness * c0 + c1;
                half a004 = min(r.x * r.x, exp2(half(-9.28) * NoV)) * r.x + r.y;
                half2 ab = half2(-1.04, 1.04) * a004 + r.zw;
                return f0 * ab.x + ab.y;
            }

            // Lagarde and de Rousiers ("Moving Frostbite to PBR", 2014): occlusion of the reflection from
            // the ambient occlusion, stronger at grazing angles and on smooth surfaces. roughness = r (alpha).
            half SpecularOcclusion(half NoV, half ao, half roughness)
            {
                return saturate(PositivePow(NoV + ao, exp2(half(-16.0) * roughness - half(1.0))) - half(1.0) + ao);
            }

            // Reflections the normal map tilts under the geometric surface see the inside of the gun:
            // fade them out (horizon occlusion, Jimenez et al. 2016 / Marmoset, k = 1.3).
            half HorizonFade(half3 R, half3 geometricNormal)
            {
                half h = saturate(half(1.0) + half(1.3) * dot(R, geometricNormal));
                return h * h;
            }

            // Geometric specular anti-aliasing (Kaplanyan, Hill, Patney and Lefohn 2016; Tokuyoshi and
            // Kaplanyan 2019; Core RP's NormalFiltering): the variance of the shading normal across the
            // pixel, from its screen-space derivatives, added to the GGX alpha^2 and clamped. Float maths:
            // a pixel's normal change can be under half's resolution near 1.
            half SpecularAntiAliasing(half perceptualSmoothness, float3 normalWS)
            {
                float3 du = ddx(normalWS);
                float3 dv = ddy(normalWS);
                float variance = float(_SpecularAAVariance) * (dot(du, du) + dot(dv, dv));
                float kernel = min(2.0 * variance, float(_SpecularAAThreshold) * float(_SpecularAAThreshold));
                float perceptualRoughness = 1.0 - float(perceptualSmoothness);
                float roughness = perceptualRoughness * perceptualRoughness;
                float roughness2 = saturate(roughness * roughness + kernel);
                return half(1.0 - sqrt(sqrt(roughness2)));
            }

            void InitializeWeaponSurface(float2 uv, out SurfaceData s)
            {
                s = (SurfaceData)0;
                half4 albedoAlpha = SampleAlbedoAlpha(uv, TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap));
                s.albedo = albedoAlpha.rgb * _BaseColor.rgb;
                s.alpha = half(1.0);

                half detailClass = _DetailClass;
            #if defined(_METALLICSPECGLOSSMAP)
                half4 mg = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, uv);
                s.metallic = mg.r;
                s.smoothness = mg.a * _Smoothness;
                detailClass = lerp(detailClass, round(mg.b * half(3.0)), _DetailMaskFromMap);
            #else
                s.metallic = _Metallic;
                s.smoothness = _Smoothness;
            #endif
                s.smoothness = min(s.smoothness, _SmoothnessMax);
                s.specular = half3(0.0, 0.0, 0.0);

            #if defined(_OCCLUSIONMAP)
                half ao = SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, uv).g;
                s.occlusion = LerpWhiteTo(ao, _OcclusionStrength);
            #else
                s.occlusion = half(1.0);
            #endif

                s.normalTS = SampleNormal(uv, TEXTURE2D_ARGS(_BumpMap, sampler_BumpMap), _BumpScale);
            #if defined(_NORMALMAP) && defined(_ROOMFIRE_DETAIL)
                // One array sample whatever the class (slice 0 for class 0, at strength 0): no branch,
                // so the derivatives of uv stay valid and every pixel costs the same.
                half3 classOf = saturate(half(1.0) - abs(detailClass.xxx - half3(1.0, 2.0, 3.0)));
                half detailStrength = dot(_DetailStrengths.xyz, classOf) * _DetailNormalMapScale;
                half slice = max(detailClass - half(1.0), half(0.0));
                half3 packedDetail = SAMPLE_TEXTURE2D_ARRAY(_DetailNormalArray, sampler_DetailNormalArray, uv * _DetailTiling, slice).rgb;
                // Default-type texture (no platform swizzle): xy = rgb * 2 - 1, slope scaled, z rebuilt
                half3 detailTS = normalize(half3((packedDetail.xy * half(2.0) - half(1.0)) * detailStrength, half(1.0)));
                s.normalTS = normalize(BlendNormalRNM(normalize(s.normalTS), detailTS));
            #endif
                s.emission = half3(0.0, 0.0, 0.0);
                s.clearCoatMask = half(0.0);
                s.clearCoatSmoothness = half(0.0);
            }

            half4 WeaponFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                SurfaceData surfaceData;
                InitializeWeaponSurface(input.uv, surfaceData);

                half3 geometricNormalWS = NormalizeNormalPerPixel(input.normalWS);

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.positionCS = input.positionCS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
            #if defined(_NORMALMAP)
                float sgn = input.tangentWS.w;
                float3 bitangent = sgn * cross(input.normalWS.xyz, input.tangentWS.xyz);
                half3x3 tangentToWorld = half3x3(input.tangentWS.xyz, bitangent.xyz, input.normalWS.xyz);
                inputData.tangentToWorld = tangentToWorld;
                inputData.normalWS = NormalizeNormalPerPixel(TransformTangentToWorld(surfaceData.normalTS, tangentToWorld));
            #else
                inputData.normalWS = geometricNormalWS;
            #endif
            #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                inputData.shadowCoord = input.shadowCoord;
            #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);
            #else
                inputData.shadowCoord = float4(0, 0, 0, 0);
            #endif
            #ifdef _ADDITIONAL_LIGHTS_VERTEX
                inputData.vertexLighting = input.vertexLight;
            #endif
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.bakedGI = SampleSHPixel(input.vertexSH, inputData.normalWS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                surfaceData.smoothness = SpecularAntiAliasing(surfaceData.smoothness, inputData.normalWS);

                BRDFData brdfData;
                InitializeBRDFData(surfaceData, brdfData);

                half3 N = inputData.normalWS;
                half3 V = inputData.viewDirectionWS;
                AmbientOcclusionFactor aoFactor = CreateAmbientOcclusionFactor(inputData, surfaceData);
                half4 shadowMask = inputData.shadowMask;

                // Direct light, diffuse and specular kept apart so only the specular gets the shoulder.
                half3 diffuse = half3(0.0, 0.0, 0.0);
                half3 specular = half3(0.0, 0.0, 0.0);

                Light mainLight = GetMainLight(inputData, shadowMask, aoFactor);
                {
                    half NdotL = saturate(dot(N, mainLight.direction));
                    // The player's head and body shadow a light from above (sky occlusion, DECISIONS 72).
                    half overhead = lerp(half(1.0), _OverheadOcclusion, saturate(mainLight.direction.y));
                    half3 radiance = mainLight.color * (mainLight.distanceAttenuation * mainLight.shadowAttenuation * NdotL * overhead);
                    diffuse += brdfData.diffuse * radiance;
                    specular += brdfData.specular * DirectBRDFSpecular(brdfData, N, mainLight.direction, V) * radiance;
                }

            #if defined(_ADDITIONAL_LIGHTS)
                uint pixelLightCount = GetAdditionalLightsCount();
                #if USE_CLUSTER_LIGHT_LOOP
                [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                    Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor);
                    half NdotL = saturate(dot(N, light.direction));
                    half3 radiance = light.color * (light.distanceAttenuation * light.shadowAttenuation * NdotL);
                    diffuse += brdfData.diffuse * radiance;
                    specular += brdfData.specular * DirectBRDFSpecular(brdfData, N, light.direction, V) * radiance;
                }
                #endif
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor);
                    half NdotL = saturate(dot(N, light.direction));
                    half3 radiance = light.color * (light.distanceAttenuation * light.shadowAttenuation * NdotL);
                    diffuse += brdfData.diffuse * radiance;
                    specular += brdfData.specular * DirectBRDFSpecular(brdfData, N, light.direction, V) * radiance;
                LIGHT_LOOP_END
            #endif
            #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                diffuse += inputData.vertexLighting * brdfData.diffuse;
            #endif

                // Indirect: ambient probe for diffuse; reflection probes (blended down to the custom
                // interior cubemap, which carries the light estimate's colour) for specular, through the
                // fitted environment BRDF, specular occlusion and the horizon fade.
                half occlusion = surfaceData.occlusion * aoFactor.indirectAmbientOcclusion;
                half3 R = reflect(-V, N);
                half NoV = saturate(dot(N, V));
                half3 envSpecular = GlossyEnvironmentReflection(R, inputData.positionWS, brdfData.perceptualRoughness,
                                                                half(1.0), inputData.normalizedScreenSpaceUV);
                envSpecular *= lerp(half3(1.0, 1.0, 1.0), _RoomfireReflectionTint.rgb, _RoomfireReflectionTint.w);
                half specularOcclusion = SpecularOcclusion(NoV, occlusion, brdfData.roughness) * HorizonFade(R, geometricNormalWS);
                half skyOcclusion = lerp(half(1.0), _SkyOcclusion, saturate(N.y));
                diffuse += inputData.bakedGI * skyOcclusion * brdfData.diffuse * occlusion;
                specular += envSpecular * EnvironmentBRDFApprox(brdfData.specular, brdfData.perceptualRoughness, NoV) * specularOcclusion;

                half3 color = diffuse + HighlightShoulder(specular, _HighlightKnee);

                // Thin rim on the geometric normal, in the ambient light arriving at that normal.
                half rimNoV = saturate(dot(geometricNormalWS, V));
                half rim = PositivePow(half(1.0) - rimNoV, _RimPower) * _RimStrength;
                color += rim * _RimColor.rgb * inputData.bakedGI * surfaceData.occlusion;

                // Sensor-like grain: one value per pixel, new every 1/30 s, stronger as the room darkens.
                uint3 grainSeed = uint3(uint2(input.positionCS.xy), (uint)(_Time.y * 30.0));
                half grain = half(GenerateHashedRandomFloat(grainSeed)) * half(2.0) - half(1.0);
                half grainAmount = lerp(_GrainBright, _GrainDark, saturate(_RoomfireDarkness));
                half3 gammaColor = sqrt(max(color, half3(0.0, 0.0, 0.0))) + grain * grainAmount;
                color = gammaColor * gammaColor * step(half3(0.0, 0.0, 0.0), gammaColor);

            #if REAL_IS_HALF
                color = min(color, HALF_MAX);
            #endif
                return half4(color, half(1.0));
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma shader_feature_local _NORMALMAP
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 texcoord   : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
            #if defined(_NORMALMAP)
                half4 tangentWS   : TEXCOORD2;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthNormalsVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                output.normalWS = normalInput.normalWS;
            #if defined(_NORMALMAP)
                real sign = input.tangentOS.w * GetOddNegativeScale();
                output.tangentWS = half4(normalInput.tangentWS.xyz, sign);
            #endif
                return output;
            }

            half4 DepthNormalsFragment(Varyings input) : SV_Target0
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

            #if defined(_NORMALMAP)
                float sgn = input.tangentWS.w;
                float3 bitangent = sgn * cross(input.normalWS.xyz, input.tangentWS.xyz);
                float3 normalTS = SampleNormal(input.uv, TEXTURE2D_ARGS(_BumpMap, sampler_BumpMap), _BumpScale);
                float3 normalWS = TransformTangentToWorld(normalTS, half3x3(input.tangentWS.xyz, bitangent.xyz, input.normalWS.xyz));
            #else
                float3 normalWS = input.normalWS;
            #endif
            #if defined(_GBUFFER_NORMALS_OCT)
                normalWS = normalize(normalWS);
                float2 octNormalWS = PackNormalOctQuadEncode(normalWS);
                float2 remappedOctNormalWS = saturate(octNormalWS * 0.5 + 0.5);
                half3 packedNormalWS = PackFloat2To888(remappedOctNormalWS);
                return half4(packedNormalWS, 0.0);
            #else
                return half4(NormalizeNormalPerPixel(normalWS), 0.0);
            #endif
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
