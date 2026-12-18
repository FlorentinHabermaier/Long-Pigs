// Long Pigs grass, after https://roystan.net/articles/grass-shader/ but Metal-safe: no geometry / tessellation stage.
// The blades are real vertices baked by GrassField.cs into chunk meshes. Every vertex of a blade stores
//   POSITION   = the blade root (object space; the chunks sit at the world origin with identity transform)
//   TEXCOORD0  = (side -0.5 .. 0.5 (0 at the tip), height fraction t 0 .. 1)
//   TEXCOORD1  = (facing angle in radians, height random 0..1, width random 0..1, bend random -1..1)
// and the vertex stage builds the tapered, bent, wind-blown blade from that. Blades on occupied grid cells
// (_GrassOccupancy, one texel per cell, R = 1 occupied) collapse to their root and rasterise nothing.
Shader "LongPigs/Grass"
{
    Properties
    {
        _TopColor ("Top Color", Color) = (0.56, 0.78, 0.30, 1)
        _BottomColor ("Bottom Color", Color) = (0.10, 0.28, 0.08, 1)
        _ColorVariation ("Per-blade Color Variation", Range(0, 1)) = 0.25
        _Translucency ("Translucency", Range(0, 1)) = 0.25
        _AmbientStrength ("Ambient Strength", Range(0, 2)) = 1
        _ShadowStrength ("Shadow Strength", Range(0, 1)) = 0.8

        _BladeHeight ("Blade Height", Float) = 0.28
        _BladeHeightRandom ("Blade Height Random", Range(0, 1)) = 0
        _BladeWidth ("Blade Width", Float) = 0.07
        _BladeWidthRandom ("Blade Width Random", Range(0, 1)) = 0.3
        _BendAmount ("Forward Bend", Float) = 0.35
        _Curvature ("Curvature", Range(1, 4)) = 2
        _HeightScale ("Global Height Scale", Range(0, 1)) = 1

        _WindTex ("Wind Distortion (RG)", 2D) = "gray" {}
        _WindDirection ("Wind Direction (XY = world XZ)", Vector) = (1, 0.4, 0, 0)
        _WindStrength ("Wind Strength", Float) = 0.45
        _WindFrequency ("Wind Scroll Speed", Float) = 0.06
        _WindTiling ("Wind Tiling", Float) = 0.06
        _WindGust ("Wind Directional Bias", Float) = 0.6

        _GrassOccupancy ("Occupancy (R = occupied)", 2D) = "black" {}
        _GridParams ("Grid (origin x, origin z, cells x, cells z)", Vector) = (0, 0, 50, 50)
        _CellSize ("Cell Size", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _TopColor;
            half4 _BottomColor;
            half _ColorVariation;
            half _Translucency;
            half _AmbientStrength;
            half _ShadowStrength;
            float _BladeHeight;
            float _BladeHeightRandom;
            float _BladeWidth;
            float _BladeWidthRandom;
            float _BendAmount;
            float _Curvature;
            float _HeightScale;
            float4 _WindTex_ST;
            float4 _WindDirection;
            float _WindStrength;
            float _WindFrequency;
            float _WindTiling;
            float _WindGust;
            float4 _GrassOccupancy_ST;
            float4 _GridParams;
            float _CellSize;
        CBUFFER_END

        TEXTURE2D(_WindTex);        SAMPLER(sampler_WindTex);
        TEXTURE2D(_GrassOccupancy); SAMPLER(sampler_GrassOccupancy);

        struct GrassAttributes
        {
            float4 positionOS : POSITION;
            float2 uv         : TEXCOORD0;
            float4 blade      : TEXCOORD1;
        };

        struct GrassBlade
        {
            float3 positionWS;
            float3 normalWS;
            float  t;
            float  tint;
        };

        GrassBlade BuildBlade(GrassAttributes v)
        {
            GrassBlade o;
            float3 root = TransformObjectToWorld(v.positionOS.xyz);

            // Occupancy: one point-sampled texel per grid cell.
            float2 cell = floor((root.xz - _GridParams.xy) / max(_CellSize, 1e-4));
            float2 maskUV = (cell + 0.5) / max(_GridParams.zw, 1.0);
            float occupied = SAMPLE_TEXTURE2D_LOD(_GrassOccupancy, sampler_GrassOccupancy, maskUV, 0).r;
            float show = 1.0 - step(0.5, occupied);

            float t = v.uv.y;
            float h = _BladeHeight * max(0.05, 1.0 + (v.blade.y * 2.0 - 1.0) * _BladeHeightRandom) * _HeightScale * show;
            float w = _BladeWidth * max(0.05, 1.0 + (v.blade.z * 2.0 - 1.0) * _BladeWidthRandom) * show;

            float s, c;
            sincos(v.blade.x, s, c);
            float3 side = float3(c, 0.0, s);
            float3 fwd  = float3(-s, 0.0, c);

            // Wind: scrolling distortion texture, sampled once per blade (at the root).
            float2 windUV = root.xz * _WindTiling + _WindDirection.xy * (_Time.y * _WindFrequency);
            float2 windSample = SAMPLE_TEXTURE2D_LOD(_WindTex, sampler_WindTex, windUV, 0).rg * 2.0 - 1.0;
            float2 wind = (windSample + _WindDirection.xy * _WindGust) * _WindStrength;

            // Horizontal lean per unit height (own forward bend + wind), applied along pow(t, curvature).
            float3 lean = fwd * (v.blade.w * _BendAmount) + float3(wind.x, 0.0, wind.y);
            float bendT = pow(max(t, 1e-4), _Curvature);
            // Leaning blades get shorter so they do not stretch.
            float rise = h * t * rsqrt(1.0 + dot(lean, lean));

            o.positionWS = root
                         + side * (v.uv.x * w * (1.0 - t))
                         + lean * (h * bendT)
                         + float3(0.0, rise, 0.0);

            // Mostly-up normal tilted with the blade's facing / lean: reads well from the top-down camera.
            o.normalWS = normalize(float3(0.0, 1.0, 0.0) + fwd * 0.35 - lean * 0.5);
            o.t = t;
            o.tint = v.blade.z;
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 data       : TEXCOORD2; // x = t, y = tint random
                float  fogFactor  : TEXCOORD3;
            };

            Varyings Vert(GrassAttributes v)
            {
                GrassBlade b = BuildBlade(v);
                Varyings o;
                o.positionWS = b.positionWS;
                o.positionCS = TransformWorldToHClip(b.positionWS);
                o.normalWS = b.normalWS;
                o.data = float2(b.t, b.tint);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                half3 albedo = lerp(_BottomColor.rgb, _TopColor.rgb, saturate(i.data.x));
                albedo *= 1.0 + (i.data.y - 0.5) * _ColorVariation;

                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half shadow = lerp(1.0, mainLight.shadowAttenuation, _ShadowStrength);
                half ndotl = saturate(dot(n, mainLight.direction));
                half3 direct = mainLight.color * (saturate(ndotl + _Translucency) * shadow * mainLight.distanceAttenuation);
                half3 ambient = SampleSH(n) * _AmbientStrength;

                half3 color = albedo * (direct + ambient);
                color = MixFog(color, i.fogFactor);
                return half4(color, 1.0);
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

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            float4 ShadowVert(GrassAttributes v) : SV_POSITION
            {
                GrassBlade b = BuildBlade(v);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - b.positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(b.positionWS, b.normalWS, lightDirectionWS));
                return ApplyShadowClamping(positionCS);
            }

            half4 ShadowFrag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            float4 DepthVert(GrassAttributes v) : SV_POSITION
            {
                return TransformWorldToHClip(BuildBlade(v).positionWS);
            }

            half DepthFrag(float4 positionCS : SV_POSITION) : SV_Target
            {
                return positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthNormalsVert
            #pragma fragment DepthNormalsFrag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            struct DNVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
            };

            DNVaryings DepthNormalsVert(GrassAttributes v)
            {
                GrassBlade b = BuildBlade(v);
                DNVaryings o;
                o.positionCS = TransformWorldToHClip(b.positionWS);
                o.normalWS = b.normalWS;
                return o;
            }

            half4 DepthNormalsFrag(DNVaryings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
            #if defined(_GBUFFER_NORMALS_OCT)
                float2 oct = PackNormalOctQuadEncode(n);
                half3 packed = PackFloat2To888(saturate(oct * 0.5 + 0.5));
                return half4(packed, 0.0);
            #else
                return half4(n, 0.0);
            #endif
            }
            ENDHLSL
        }
    }

    FallBack Off
}
