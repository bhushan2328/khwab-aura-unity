// KhwabAura — KhwabAuraCloud.shader
// Procedural FBM cloud shader for the KhwabAura sky system.
// Renders large flat cloud planes as alpha-blended transparent geometry
// composited over the procedural skybox.
//
// Render queue: Transparent (3000) — draws AFTER skybox in URP's
// BeforeRenderingTransparents pass (event 450 > BeforeRenderingSkybox 350).
//
// Mobile-safe:
//   - No Texture3D, no compute, no depth reads
//   - Configurable octave count via _OctaveBlend (0 = 1 octave, 1 = 2 octaves)
//   - Soft particles disabled (requires no depth texture)
//
// Visual features per pixel:
//   1. Two-layer FBM (base shape + detail)
//   2. Smooth edge thresholding (smoothstep coverage)
//   3. Top-lit vs underside darkening via sun direction
//   4. Silver lining at cloud edges
//   5. Atmospheric horizon fade
//   6. Domain warping for organic (non-repeating) variation
//   7. Layer-specific wisp / cirrus distortion
//
// All environment parameters are pushed via MaterialPropertyBlock — no
// material instantiation. Shader property IDs are cached by consumers.

Shader "KhwabAura/Cloud"
{
    Properties
    {
        // --- Layer identity ---
        [Header(Layer Identity)]
        _LayerType          ("Layer Type (0=Low 1=Mid 2=High)", Range(0,2)) = 0
        _Altitude           ("Altitude (scene units)",          Float)       = 300

        // --- Shape ---
        [Header(Shape)]
        _BaseScale          ("Base Noise Scale",    Range(0.0001, 0.005)) = 0.0008
        _DetailScale        ("Detail Noise Scale",  Range(0.001,  0.02))  = 0.006
        _Coverage           ("Coverage",            Range(0, 1))          = 0.55
        _SoftEdge           ("Edge Softness",       Range(0.01, 0.5))     = 0.18
        _DomainWarpAmt      ("Domain Warp Amount",  Range(0, 3))          = 1.4
        _OctaveBlend        ("Detail Octave Weight",Range(0, 1))          = 1.0

        // --- Density / Opacity ---
        [Header(Density)]
        _DensityMult        ("Density Multiplier",  Range(0, 2))          = 1.0
        _AlphaMin           ("Alpha Floor",         Range(0, 0.3))        = 0.0

        // --- Lighting ---
        [Header(Lighting)]
        _CloudTopColor      ("Cloud Top Color",     Color) = (1.0, 0.98, 0.95, 1)
        _CloudBaseColor     ("Cloud Base Color",    Color) = (0.55, 0.56, 0.60, 1)
        _SunColor           ("Sun Color",           Color) = (1.0, 0.97, 0.88, 1)
        _SunDirection       ("Sun Direction (world)",Vector) = (0.5, 0.6, 0.5, 0)
        _SunIntensity       ("Sun Intensity Mult",  Range(0, 1))          = 1.0
        _SilverLiningStr    ("Silver Lining Strength", Range(0, 1))       = 0.25
        _BaseShading        ("Base Shadow Depth",   Range(0, 1))          = 0.45
        _NightDimming       ("Night Dimming",       Range(0, 1))          = 0.0

        // --- Horizon & Atmosphere ---
        [Header(Atmosphere)]
        _HorizonFade        ("Horizon Fade Radius", Range(0, 1))          = 0.72
        _HorizonFadePow     ("Horizon Fade Power",  Range(0.5, 4))        = 2.0
        _AtmosphericHaze    ("Atmospheric Haze",    Range(0, 1))          = 0.0

        // --- Wind (accumulated externally) ---
        [Header(Wind)]
        _WindOffset         ("Wind UV Offset",      Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "Queue"             = "Transparent"
            "RenderType"        = "Transparent"
            "RenderPipeline"    = "UniversalPipeline"
            "IgnoreProjector"   = "True"
        }

        Pass
        {
            Name "CloudForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off                // double-sided: top and bottom visible

            HLSLPROGRAM
            #pragma vertex   CloudVert
            #pragma fragment CloudFrag
            #pragma target 3.0

            // --- URP core includes ---
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            // ─────────────────────────────────────────────────────────────────
            // Shader properties — must match CBUFFER for SRP Batcher compat.
            // Runtime values are pushed via MaterialPropertyBlock so they sit
            // outside the CBUFFER but are still per-draw (no GC overhead).
            // ─────────────────────────────────────────────────────────────────
            CBUFFER_START(UnityPerMaterial)
                float   _LayerType;
                float   _Altitude;
                float   _BaseScale;
                float   _DetailScale;
                float   _Coverage;
                float   _SoftEdge;
                float   _DomainWarpAmt;
                float   _OctaveBlend;
                float   _DensityMult;
                float   _AlphaMin;
                float4  _CloudTopColor;
                float4  _CloudBaseColor;
                float4  _SunColor;
                float4  _SunDirection;
                float   _SunIntensity;
                float   _SilverLiningStr;
                float   _BaseShading;
                float   _NightDimming;
                float   _HorizonFade;
                float   _HorizonFadePow;
                float   _AtmosphericHaze;
                float4  _WindOffset;
            CBUFFER_END

            // ─────────────────────────────────────────────────────────────────
            // Lightweight 2D value noise — hash-based, no texture lookups.
            // Using a well-distributed hash gives organic-looking variation
            // without visible texture tiling seams.
            // ─────────────────────────────────────────────────────────────────
            float2 Hash2(float2 p)
            {
                p = float2(dot(p, float2(127.1, 311.7)),
                           dot(p, float2(269.5, 183.3)));
                return -1.0 + 2.0 * frac(sin(p) * 43758.5453123);
            }

            // Gradient noise (Perlin-style) — range −1 … +1
            float GradNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);   // smoothstep curve

                float a = dot(Hash2(i + float2(0,0)), f - float2(0,0));
                float b = dot(Hash2(i + float2(1,0)), f - float2(1,0));
                float c = dot(Hash2(i + float2(0,1)), f - float2(0,1));
                float d = dot(Hash2(i + float2(1,1)), f - float2(1,1));

                return lerp(lerp(a, b, u.x),
                            lerp(c, d, u.x), u.y);
            }

            // FBM: sum several octaves of gradient noise.
            // n=1 → one octave (mobile), n=2 → two octaves (PC).
            float FBM(float2 p, int octaves)
            {
                float v = 0.0;
                float a = 0.5;
                float2 shift = float2(100, 100);
                for (int i = 0; i < octaves; i++)
                {
                    v += a * GradNoise(p);
                    p  = p * 2.0 + shift;
                    a *= 0.5;
                }
                return v;
            }

            // Domain-warped FBM: distorts the sample coordinate by a
            // secondary noise field first, breaking up uniform grid repetition.
            float WarpedFBM(float2 p, float warpAmt, int octaves)
            {
                // First: sample a warp vector from noise
                float2 warp;
                warp.x = GradNoise(p + float2(0.0,  0.0));
                warp.y = GradNoise(p + float2(5.2,  1.3));
                return FBM(p + warpAmt * warp, octaves);
            }

            // Cirrus-specific: elongated striations along one axis.
            float CirrusNoise(float2 p)
            {
                // Stretch horizontally for wispy striation appearance
                float2 q = float2(p.x * 0.4, p.y * 2.2);
                float v = WarpedFBM(q, _DomainWarpAmt * 0.5, 2);
                // Second layer at different angle for fibrous cross-hatch
                float2 r = float2(p.x * 1.8 + 3.1, p.y * 0.5 + 1.7);
                v += 0.35 * GradNoise(r);
                return v;
            }

            // ─────────────────────────────────────────────────────────────────
            // Vertex struct
            // ─────────────────────────────────────────────────────────────────
            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                float3 normalWS    : TEXCOORD2;
                float  horizonFade : TEXCOORD3;   // pre-computed in vertex for perf
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // ─────────────────────────────────────────────────────────────────
            // Vertex shader
            // ─────────────────────────────────────────────────────────────────
            Varyings CloudVert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS   = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv         = IN.uv;

                // Horizon fade: distance from centre of cloud plane in UV space.
                // uv goes 0..1; centre = 0.5. Normalized radial distance 0..1.
                float2 centredUV = IN.uv - 0.5;
                float  radialDist = length(centredUV) * 2.0;   // 0 at centre, 1 at corner
                // Fade starts at _HorizonFade radius
                float  fadeStart = _HorizonFade;
                float  f = saturate((radialDist - fadeStart) / (1.0 - fadeStart + 0.001));
                OUT.horizonFade = 1.0 - pow(f, _HorizonFadePow);

                return OUT;
            }

            // ─────────────────────────────────────────────────────────────────
            // Fragment shader
            // ─────────────────────────────────────────────────────────────────
            float4 CloudFrag(Varyings IN) : SV_Target
            {
                // ── 1. UV coordinate with wind offset ────────────────────────
                float2 uv = IN.uv + _WindOffset.xy;

                // ── 2. Sample noise according to layer type ──────────────────
                float2 baseUV   = uv * (_BaseScale * 2000.0);
                float2 detailUV = uv * (_DetailScale * 2000.0);

                float baseNoise;
                float detailNoise;

                int baseOctaves   = 2;
                int detailOctaves = max(1, (int)(1.5 + _OctaveBlend));

                if (_LayerType > 1.5)
                {
                    // High / Cirrus: wispy elongated streaks
                    baseNoise   = CirrusNoise(baseUV * 0.7);
                    detailNoise = GradNoise(detailUV * 1.3 + float2(7.3, 2.1));
                }
                else if (_LayerType > 0.5)
                {
                    // Mid / Altocumulus: broken patches
                    baseNoise   = WarpedFBM(baseUV, _DomainWarpAmt, baseOctaves);
                    // Second warp pass for extra organic breakup
                    detailNoise = WarpedFBM(detailUV + float2(3.7, 8.4),
                                            _DomainWarpAmt * 0.6, detailOctaves);
                }
                else
                {
                    // Low / Cumulus: large soft masses with smaller detail
                    baseNoise   = WarpedFBM(baseUV, _DomainWarpAmt, baseOctaves);
                    detailNoise = WarpedFBM(detailUV * 0.8 + float2(1.7, 4.2),
                                            _DomainWarpAmt * 0.8, detailOctaves);
                }

                // Blend base + detail (detail octave weight driven by _OctaveBlend)
                float noise = baseNoise + _OctaveBlend * 0.35 * detailNoise;
                // Map noise from [-~1 .. +~1] to [0..1]
                noise = noise * 0.5 + 0.5;

                // ── 3. Coverage thresholding — smooth edges ──────────────────
                // Remap so that coverage=0 → no clouds, coverage=1 → full overcast.
                // smoothstep gives a probability gradient around the threshold.
                float threshold  = 1.0 - _Coverage;
                float cloudValue = smoothstep(threshold - _SoftEdge,
                                              threshold + _SoftEdge,
                                              noise);

                // ── 4. Horizon fade + atmospheric haze ───────────────────────
                cloudValue *= IN.horizonFade;
                cloudValue *= 1.0 - _AtmosphericHaze * 0.4;

                // ── 5. Alpha ─────────────────────────────────────────────────
                float alpha = saturate(cloudValue * _DensityMult);
                alpha = max(alpha, _AlphaMin * cloudValue);

                // Early discard for invisible pixels (performance on mobile)
                clip(alpha - 0.005);

                // ── 6. Lighting ───────────────────────────────────────────────
                // sun direction in world space (unit vector toward sun)
                float3 sunDir = normalize(_SunDirection.xyz);

                // Top-lit vs underside: use fragment world normal.
                // The plane is double-sided; for upper fragments normal is +Y,
                // for lower fragments normal is -Y.
                float3 N = normalize(IN.normalWS);
                // Positive dot = top-facing (sun-lit), negative = underside.
                float  upDot   = dot(N, float3(0,1,0));
                // Sun contribution: how directly does the sun hit the cloud top?
                float  sunDot  = saturate(dot(N, sunDir));

                // Base lighting gradient: mix top and base color by
                // how much cloud density we have (thick clouds have darker bases)
                // and by upward-facing direction.
                float  heightGrad = saturate(upDot * 0.5 + 0.5);  // 0=underside, 1=top
                // Thick cloud interiors are darker: use cloudValue as thickness proxy
                float  thicknessShadow = lerp(1.0, 1.0 - _BaseShading,
                                              saturate((cloudValue - 0.3) / 0.7));
                float3 baseColor = lerp(_CloudBaseColor.rgb, _CloudTopColor.rgb,
                                        heightGrad * thicknessShadow);

                // Sun tinting: apply sun color scaled by intensity
                float3 sunContrib = _SunColor.rgb * (sunDot * _SunIntensity * 0.6);
                float3 lit = baseColor + sunContrib;

                // ── 7. Silver lining ─────────────────────────────────────────
                // Rim glow at cloud edges (where noise is near the threshold)
                // — characteristic backlit cloud halo effect.
                float  edgeDist     = abs(cloudValue - 0.5) * 2.0;   // 0 = edge, 1 = centre
                float  silverRim    = saturate(1.0 - edgeDist * edgeDist);
                // Only on sun-facing edges (cloud towards sun gets halo)
                float  sunFacing    = saturate(dot(normalize(
                                        IN.positionWS - _WorldSpaceCameraPos), -sunDir) * 0.5 + 0.5);
                silverRim *= sunFacing * _SilverLiningStr * _SunIntensity;
                lit += _SunColor.rgb * silverRim;

                // ── 8. Night dimming ──────────────────────────────────────────
                // At night clouds appear as dark silhouettes, lit only by ambient.
                // _NightDimming → 1 at full night (driven by StarVisibility).
                lit = lerp(lit, lit * 0.08 + _CloudBaseColor.rgb * 0.06,
                           _NightDimming);

                // ── 9. Final colour ───────────────────────────────────────────
                // Clamp to HDR-safe range but allow slight overbright for sun glints
                lit = max(0, lit);

                return float4(lit, alpha);
            }

            ENDHLSL
        }

        // Shadow caster pass — clouds do not need to cast shadows (sky layer)
        // Omit shadow pass intentionally for performance.
    }

    FallBack "Universal Render Pipeline/Unlit"
}
