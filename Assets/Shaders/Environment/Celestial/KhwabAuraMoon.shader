// KhwabAura — Moon Shader
// Mobile-safe billboard shader for the procedural moon disc.
// Draws a lit disc with a phase-shadow overlay using SDF circle masking.
// Renders in Transparent queue so it composites onto the skybox.
//
// Phase convention (from EnvironmentState.MoonPhase):
//   0.0  = New Moon      (fully dark)
//   0.25 = First Quarter (right half lit)
//   0.5  = Full Moon     (fully lit)
//   0.75 = Last Quarter  (left half lit)
//   1.0  = New Moon      (fully dark)

Shader "KhwabAura/Moon"
{
    Properties
    {
        // Disc base colour (cool white)
        _MoonColor      ("Moon Color",      Color)  = (0.92, 0.92, 0.88, 1.0)
        // Shadow colour for the unlit portion
        _ShadowColor    ("Shadow Color",    Color)  = (0.03, 0.04, 0.08, 0.0)
        // Overall opacity (driven by CelestialSystem at runtime)
        _Alpha          ("Alpha",           Range(0,1)) = 1.0
        // 0=new, 0.25=first qtr, 0.5=full, 0.75=last qtr, 1=new
        _Phase          ("Moon Phase 0-1",  Range(0,1)) = 0.5
        // Disc radius in UV space (0-1 UV centred at 0.5,0.5)
        _DiscRadius     ("Disc Radius",     Range(0.1, 0.5)) = 0.44
        // Soft edge feather width
        _EdgeFeather    ("Edge Feather",    Range(0.005, 0.05)) = 0.015
        // Subtle limb-darkening strength
        _LimbDarken     ("Limb Darken",     Range(0.0, 0.6)) = 0.35
        // Glow halo width around disc
        _GlowWidth      ("Glow Width",      Range(0.0, 0.3)) = 0.08
        _GlowIntensity  ("Glow Intensity",  Range(0.0, 1.0)) = 0.3
    }

    SubShader
    {
        Tags
        {
            "RenderType"        = "Transparent"
            "Queue"             = "Transparent+5"
            "RenderPipeline"    = "UniversalPipeline"
            "IgnoreProjector"   = "True"
        }

        Pass
        {
            Name "MoonPass"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex   vert
            #pragma fragment frag
            #pragma target   2.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _MoonColor;
                float4 _ShadowColor;
                float  _Alpha;
                float  _Phase;
                float  _DiscRadius;
                float  _EdgeFeather;
                float  _LimbDarken;
                float  _GlowWidth;
                float  _GlowIntensity;
            CBUFFER_END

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

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            float4 frag(Varyings IN) : SV_Target
            {
                float2 uv = IN.uv - 0.5; // centre at origin

                // ── Disc SDF ─────────────────────────────────────────────────
                float dist = length(uv);
                float disc = 1.0 - smoothstep(_DiscRadius - _EdgeFeather,
                                               _DiscRadius,
                                               dist);

                // ── Glow halo (outside disc) ──────────────────────────────────
                float glowInner = _DiscRadius;
                float glowOuter = _DiscRadius + _GlowWidth;
                float glow      = (1.0 - smoothstep(glowInner, glowOuter, dist))
                                * (1.0 - disc)
                                * _GlowIntensity;

                // ── Moon phase shadow ─────────────────────────────────────────
                // phase in [-1,1]: -1=new, 0=half, +1=full
                // Convert 0-1 MoonPhase to shadow terminator x position.
                // phase=0(new): terminator at centre, left side lit → fully dark
                // phase=0.5(full): entire disc lit
                // We remap: 0→-1 (new,dark), 0.25→0 (first qtr), 0.5→+1 (full), 0.75→0 (last qtr)
                float p = _Phase;
                float shadow;

                // Phase 0–0.5: waxing (lit from right)
                // Phase 0.5–1: waning (lit from left)
                float litFraction; // 0=new, 1=full
                float side;        // +1=right lit (waxing), -1=left lit (waning)

                if (p <= 0.5)
                {
                    litFraction = p * 2.0;       // 0→0.0, 0.25→0.5, 0.5→1.0
                    side = 1.0;                  // right side illuminated
                }
                else
                {
                    litFraction = (1.0 - p) * 2.0; // 0.5→1.0, 0.75→0.5, 1.0→0.0
                    side = -1.0;                 // left side illuminated
                }

                // Terminator x position (shadow boundary)
                // litFraction=1 (full): terminator at -1 (beyond left edge, fully lit)
                // litFraction=0 (new):  terminator at +1 (beyond right edge, fully dark)
                // Map litFraction [0,1] → terminatorX [+1,-1]
                float terminatorX = 1.0 - 2.0 * litFraction;

                // Shadow: pixel is in shadow if side*uv.x < terminatorX (shadowed side)
                // Use ellipse x scaled by radius to get proper terminator shape
                float scaledX = uv.x * side;  // side flips so shadow is always on same side
                shadow = smoothstep(terminatorX - _EdgeFeather * 2.0,
                                    terminatorX + _EdgeFeather * 2.0,
                                    scaledX);

                // ── Limb darkening ─────────────────────────────────────────────
                float limbFactor = 1.0 - _LimbDarken * (dist / _DiscRadius);
                limbFactor = saturate(limbFactor);

                // ── Combine ───────────────────────────────────────────────────
                // Lit portion: moon colour with limb darken
                // Shadow portion: dark side (very dark, slightly blue)
                float4 litColor    = _MoonColor   * limbFactor;
                float4 shadowColor = _ShadowColor;
                float4 discColor   = lerp(litColor, shadowColor, shadow);

                // Add glow
                float4 glowColor   = float4(_MoonColor.rgb, glow);
                float4 finalColor  = lerp(discColor, glowColor,
                                          glow * (1.0 - disc));
                finalColor.rgb     = discColor.rgb + glowColor.rgb * glow;

                // Final alpha: disc alpha * overall _Alpha
                float alpha = (disc + glow) * _Alpha;

                return float4(finalColor.rgb, alpha);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
