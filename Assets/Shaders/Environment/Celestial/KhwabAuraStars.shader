// KhwabAura — KhwabAuraStars.shader
// Procedural star field using hash-based grid cells.
// No textures. Mobile-safe. Additive blending on Transparent queue.
// Render queue 3001 — appears behind clouds (3000), additive so sky shows through.

Shader "KhwabAura/Stars"
{
    Properties
    {
        _StarColor      ("Star Base Color",  Color)       = (1.0, 0.97, 0.9, 1.0)
        _StarVisibility ("Star Visibility",  Range(0,1))  = 1.0
        _StarDensity    ("Star Density",     Range(10,80)) = 40.0
        _StarSize       ("Star Size",        Range(0.01, 0.5)) = 0.08
        _Twinkle        ("Twinkle Strength", Range(0,1))  = 0.2
        _Time2          ("Time",             Float)       = 0.0
    }

    SubShader
    {
        Tags
        {
            "Queue"          = "Transparent+1"
            "RenderType"     = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector"= "True"
        }

        Pass
        {
            Name "StarsForward"
            Tags { "LightMode" = "UniversalForward" }

            // Additive blend — stars add light to the sky behind them
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex   StarsVert
            #pragma fragment StarsFrag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _StarColor;
                float  _StarVisibility;
                float  _StarDensity;
                float  _StarSize;
                float  _Twinkle;
                float  _Time2;
            CBUFFER_END

            // ── Lightweight hash functions ────────────────────────────────────
            float Hash11(float n)
            {
                return frac(sin(n) * 43758.5453123);
            }

            float Hash21(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453123);
            }

            float2 Hash22(float2 p)
            {
                float2 q = float2(dot(p, float2(127.1, 311.7)),
                                  dot(p, float2(269.5, 183.3)));
                return frac(sin(q) * 43758.5453123);
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings StarsVert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv         = IN.uv;
                return OUT;
            }

            float4 StarsFrag(Varyings IN) : SV_Target
            {
                if (_StarVisibility < 0.005) discard;

                float2 uv = IN.uv;

                // ── Grid cell star placement ──────────────────────────────────
                // Scale UV space by density to create a grid of cells
                float2 gridUV  = uv * _StarDensity;
                float2 cellID  = floor(gridUV);
                float2 cellUV  = frac(gridUV);

                // Per-cell hash determines if a star exists (cull ~35% of cells)
                float  existHash = Hash21(cellID);
                float  starExists = step(0.35, existHash);  // ~65% of cells have a star

                // Star position within cell (random offset from center)
                float2 starPos  = 0.3 + Hash22(cellID + float2(7.3, 2.1)) * 0.4;

                // Star intrinsic brightness (varies per star)
                float  brightness = lerp(0.3, 1.0, Hash21(cellID + float2(1.7, 4.2)));

                // Distance from fragment to star position within cell
                float2 toStar   = cellUV - starPos;
                float  dist     = length(toStar);

                // Star SDF: smooth point with configurable size
                float  starMask = 1.0 - smoothstep(0.0, _StarSize * 0.5, dist);
                starMask        = pow(starMask, 3.0);   // sharper core

                // ── Twinkle ───────────────────────────────────────────────────
                // Per-star unique phase and frequency for subtle oscillation
                float twinklePhase   = Hash11(existHash) * 6.2831;    // random phase 0..2π
                float twinkleFreq    = 0.5 + Hash11(existHash * 3.7) * 1.5; // 0.5..2 Hz
                float twinkle        = sin(_Time2 * twinkleFreq + twinklePhase) * 0.5 + 0.5;
                float finalBrightness= brightness * lerp(1.0, twinkle, _Twinkle);

                // ── Star colour variation ─────────────────────────────────────
                // Subtle hue shift: some stars bluer, some warmer
                float  colorHash = Hash21(cellID + float2(9.1, 5.6));
                float3 starColor = _StarColor.rgb;
                starColor       += float3(-0.05, -0.02, 0.08) * step(0.7, colorHash);  // blue stars
                starColor       += float3(0.06, 0.02, -0.04) * step(0.85, colorHash);  // warm stars
                starColor        = max(0, starColor);

                // ── Final output ──────────────────────────────────────────────
                float  finalAlpha = starMask * starExists * finalBrightness * _StarVisibility;
                float3 finalColor = starColor * finalAlpha;

                if (finalAlpha < 0.005) discard;

                // Additive blend — return premultiplied colour
                return float4(finalColor, 1.0);
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Unlit"
}
