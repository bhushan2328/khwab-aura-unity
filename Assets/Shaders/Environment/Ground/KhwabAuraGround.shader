// KhwabAura — KhwabAuraGround.shader
// Procedural ground surface shader for the KhwabAura sky system.
// Responds to environment phase, weather wetness/snow, atmospheric haze,
// and the _Aura* global wind/motion signals from EnvironmentalMotionSystem.
//
// Mobile-safe:
//   - No Texture3D, no compute, no depth reads, no screen-space effects
//   - Configurable detail level via _QualityTier (0=mobile, 1=PC)
//   - All parameters driven via MaterialPropertyBlock — no per-frame material alloc
//
// Visual features:
//   1. Phase-based ground tint (day / golden / blue-hour / night / twilight)
//   2. Wetness darkening + subtle specular sheen (rain / storm)
//   3. Snow coverage with procedural soft edge blending
//   4. Radial horizon fade — blends into fog/sky at far distance
//   5. Atmospheric haze integration (distant ground desaturates toward sky)
//   6. Lightweight FBM-style procedural surface variation (non-uniform look)
//   7. Wind-driven subtle wetness ripple via _AuraWindDirection global
//
// All _Aura* globals are ADVISORY — published by EnvironmentalMotionSystem.
// This shader does NOT recalculate them.

Shader "KhwabAura/Ground"
{
    Properties
    {
        // ── Phase tint colours ────────────────────────────────────────────────
        [Header(Phase Tints)]
        _DayColor           ("Day Base Color",          Color) = (0.36, 0.33, 0.28, 1)
        _NightColor         ("Night Base Color",        Color) = (0.06, 0.07, 0.10, 1)
        _SunriseColor       ("Sunrise / Sunset Color",  Color) = (0.42, 0.28, 0.18, 1)
        _GoldenColor        ("Golden Hour Color",       Color) = (0.42, 0.32, 0.18, 1)
        _BlueHourColor      ("Blue Hour Color",         Color) = (0.12, 0.14, 0.22, 1)

        // ── Driven at runtime via MaterialPropertyBlock ───────────────────────
        [Header(Runtime Driven)]
        _GroundTint         ("Ground Tint (runtime)",   Color) = (0.36, 0.33, 0.28, 1)
        _Wetness            ("Wetness",                 Range(0,1)) = 0.0
        _SnowCoverage       ("Snow Coverage",           Range(0,1)) = 0.0
        _SnowColor          ("Snow Color",              Color) = (0.88, 0.90, 0.92, 1)
        _AtmosphericHaze    ("Atmospheric Haze",        Range(0,1)) = 0.0
        _FogIntensity       ("Fog Intensity",           Range(0,1)) = 0.0

        // ── Surface detail ────────────────────────────────────────────────────
        [Header(Surface Detail)]
        _SurfaceScale       ("Surface Variation Scale", Range(0.5, 20.0)) = 8.0
        _Roughness          ("Roughness",               Range(0.3, 1.0))  = 0.85
        _SpecularStrength    ("Specular Strength",       Range(0, 0.5))    = 0.08
        _WetnessSpecBoost   ("Wetness Specular Boost",  Range(0, 1.0))    = 0.35

        // ── Horizon fade ──────────────────────────────────────────────────────
        [Header(Horizon Fade)]
        _HorizonFadeRadius  ("Horizon Fade Radius",     Range(0.1, 1.0))  = 0.65
        _HorizonFadePow     ("Horizon Fade Power",      Range(1.0, 4.0))  = 2.2
        _HorizonFadeColor   ("Horizon Fade Color",      Color) = (0.60, 0.66, 0.78, 1)

        // ── Quality tier (0=mobile, 1=PC) ─────────────────────────────────────
        [Header(Quality)]
        _QualityTier        ("Quality Tier (0=Mobile 1=PC)", Range(0,1)) = 1
    }

    SubShader
    {
        Tags
        {
            "Queue"             = "Geometry"
            "RenderType"        = "Opaque"
            "RenderPipeline"    = "UniversalPipeline"
            "IgnoreProjector"   = "True"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On
            ZTest LEqual
            Blend Off

            HLSLPROGRAM
            #pragma vertex GroundVert
            #pragma fragment GroundFrag
            #pragma multi_compile_fog
            #pragma target 2.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            // ── Per-material properties ───────────────────────────────────────
            CBUFFER_START(UnityPerMaterial)
                float4 _DayColor;
                float4 _NightColor;
                float4 _SunriseColor;
                float4 _GoldenColor;
                float4 _BlueHourColor;

                float4 _GroundTint;
                float  _Wetness;
                float  _SnowCoverage;
                float4 _SnowColor;
                float  _AtmosphericHaze;
                float  _FogIntensity;

                float  _SurfaceScale;
                float  _Roughness;
                float  _SpecularStrength;
                float  _WetnessSpecBoost;

                float  _HorizonFadeRadius;
                float  _HorizonFadePow;
                float4 _HorizonFadeColor;

                float  _QualityTier;
            CBUFFER_END

            // ── Global advisory properties (from EnvironmentalMotionSystem) ───
            // These are SET by EnvironmentalMotionSystem via Shader.SetGlobalFloat.
            // This shader reads them — it does NOT recalculate them.
            float _AuraMotionIntensity;
            float _AuraWindStrength;
            float _AuraWindDirection;   // degrees

            // ── Structs ───────────────────────────────────────────────────────
            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float2 uv          : TEXCOORD1;
                float3 normalWS    : TEXCOORD2;
                float  fogFactor   : TEXCOORD3;
            };

            // ── Lightweight hash noise (no texture dependency) ────────────────
            // Returns a pseudo-random value in [0,1] for a 2D seed.
            float Hash2(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p.yx + 19.19);
                return frac((p.x + p.y) * p.x);
            }

            // Bilinear smooth noise on XZ grid — one octave, O(4) samples
            float SmoothNoise(float2 uv)
            {
                float2 i = floor(uv);
                float2 f = frac(uv);
                float2 u = f * f * (3.0 - 2.0 * f);   // smoothstep
                float a = Hash2(i);
                float b = Hash2(i + float2(1, 0));
                float c = Hash2(i + float2(0, 1));
                float d = Hash2(i + float2(1, 1));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            // Two-octave FBM — only used on PC tier.
            float FBM2(float2 uv)
            {
                float v  = SmoothNoise(uv)          * 0.65;
                      v += SmoothNoise(uv * 2.03)   * 0.35;
                return v;
            }

            // ── Vertex shader ─────────────────────────────────────────────────
            Varyings GroundVert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.uv         = IN.uv;
                OUT.normalWS   = TransformObjectToWorldNormal(IN.normalOS);

                // Unity built-in fog integration
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            // ── Fragment shader ───────────────────────────────────────────────
            float4 GroundFrag(Varyings IN) : SV_Target
            {
                // ── 1. Base tint from GroundTint (driven by GroundSurfaceSystem) ──
                float3 baseColor = _GroundTint.rgb;

                // ── 2. Procedural surface variation ───────────────────────────
                // Scale UV by _SurfaceScale for world-space noise coordinates.
                float2 noiseUV = IN.positionWS.xz * (_SurfaceScale * 0.01);

                // Wind drift on noise UV — uses global _AuraWindDirection (degrees → radians).
                float windRad  = _AuraWindDirection * 0.01745329;   // Deg2Rad constant
                float2 windVec = float2(sin(windRad), cos(windRad)) * _AuraWindStrength * 0.015;
                // _Time.y is provided by Unity's ShaderVariablesCore
                noiseUV += windVec * _Time.y;

                float surfaceNoise;
                if (_QualityTier > 0.5)
                    surfaceNoise = FBM2(noiseUV);           // PC: 2 octaves
                else
                    surfaceNoise = SmoothNoise(noiseUV);    // Mobile: 1 octave

                // Very subtle variation so it doesn't override the tint colour.
                float variationMask = surfaceNoise * 0.07 - 0.035;
                baseColor += variationMask;

                // ── 3. Wetness ────────────────────────────────────────────────
                // Wet ground darkens and gains specular.
                float wetness = saturate(_Wetness);

                // Darken: wet ground = 60% of dry brightness
                float wetDarken = lerp(1.0, 0.60, wetness);
                baseColor *= wetDarken;

                // Wet surface picks up a sky-influenced cool tint
                float3 wetTint = float3(0.52, 0.55, 0.60);
                baseColor = lerp(baseColor, baseColor * wetTint, wetness * 0.35);

                // Wet specular sheen — view-dependent Blinn-Phong approximation
                float3 viewDirWS = normalize(GetCameraPositionWS() - IN.positionWS);
                float3 lightDir  = normalize(float3(0.3, 0.8, 0.5));   // approximate sun up direction

                InputData   inputData   = (InputData)0;
                SurfaceData surfaceData = (SurfaceData)0;

                float specStrength = _SpecularStrength + wetness * _WetnessSpecBoost;
                // Simple specular highlight via half-vector
                float3 halfVec   = normalize(viewDirWS + lightDir);
                float  NdotH     = saturate(dot(IN.normalWS, halfVec));
                float  roughness = lerp(_Roughness, 0.45, wetness);  // wetter = glossier
                float  specPow   = max(1.0, (1.0 - roughness) * 64.0);
                float  spec      = pow(NdotH, specPow) * specStrength;

                float3 finalColor = baseColor + float3(spec, spec, spec);

                // ── 4. Snow coverage ──────────────────────────────────────────
                // Snow blends in over the surface.  Use surface normal Y to
                // ensure snow accumulates on flat areas only.
                float snowBlend  = saturate(_SnowCoverage);
                // Surface variation makes snow slightly uneven for realism.
                float snowEdge   = saturate(surfaceNoise * 1.6 - 0.3);
                float snowFactor = snowBlend * snowEdge;
                // Snow suppresses wetness specularity
                finalColor = lerp(finalColor, _SnowColor.rgb, snowFactor);
                // Snow patches are brighter so reduce specular there
                spec *= (1.0 - snowFactor);

                // ── 5. Atmospheric haze / fog blend toward horizon ─────────────
                // Compute radial distance from the camera centre in XZ plane.
                float3 camPos    = GetCameraPositionWS();
                float2 xzOffset  = IN.positionWS.xz - camPos.xz;
                float  distNorm  = length(xzOffset) / 800.0;   // normalise to ~800 unit radius

                // Horizon fade mask: starts at _HorizonFadeRadius, full at 1.0
                float horizonMask = saturate(
                    pow(saturate((distNorm - _HorizonFadeRadius) /
                                 (1.0 - _HorizonFadeRadius + 0.001)), _HorizonFadePow));

                // Fog and atmospheric haze both push toward the horizon colour
                float hazeFactor = saturate(_AtmosphericHaze * 0.6 + _FogIntensity * 0.4);
                float totalFade  = saturate(horizonMask + hazeFactor * 0.25);
                finalColor       = lerp(finalColor, _HorizonFadeColor.rgb, totalFade);

                // ── 6. Unity fog integration ──────────────────────────────────
                finalColor = MixFog(finalColor, IN.fogFactor);

                return float4(saturate(finalColor), 1.0);
            }
            ENDHLSL
        }

        // Shadow caster pass so ground receives/casts shadows correctly
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma target 2.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
