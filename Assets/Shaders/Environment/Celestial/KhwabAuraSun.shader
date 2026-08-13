// KhwabAura — Sun Corona Shader
// Mobile-safe billboard shader for the sun's visual disc and corona glow.
// Renders behind clouds (Transparent queue) on the skybox layer.
// The Directional Light is NOT controlled here — LightingDriver owns that.
// This is purely the VISUAL representation of the sun disc in the sky.

Shader "KhwabAura/Sun"
{
    Properties
    {
        _SunCoreColor   ("Sun Core Color",   Color)     = (1.0, 0.98, 0.85, 1.0)
        _CoronaColor    ("Corona Color",     Color)     = (1.0, 0.75, 0.35, 1.0)
        _Alpha          ("Alpha",            Range(0,1)) = 1.0
        _DiscRadius     ("Disc Radius",      Range(0.01, 0.2)) = 0.06
        _CoronaRadius   ("Corona Radius",    Range(0.05, 0.5)) = 0.35
        _EdgeFeather    ("Edge Feather",     Range(0.002, 0.05)) = 0.01
        // Horizon tint: reddened near horizon (driven by CelestialSystem)
        _HorizonTint    ("Horizon Tint",     Range(0,1)) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType"        = "Transparent"
            "Queue"             = "Transparent+3"
            "RenderPipeline"    = "UniversalPipeline"
            "IgnoreProjector"   = "True"
        }

        Pass
        {
            Name "SunPass"
            Blend SrcAlpha One          // Additive blend for glowing sun
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex   vert
            #pragma fragment frag
            #pragma target   2.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _SunCoreColor;
                float4 _CoronaColor;
                float  _Alpha;
                float  _DiscRadius;
                float  _CoronaRadius;
                float  _EdgeFeather;
                float  _HorizonTint;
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
                float2 uv = IN.uv - 0.5;
                float  d  = length(uv);

                // Hard disc
                float disc   = 1.0 - smoothstep(_DiscRadius - _EdgeFeather,
                                                 _DiscRadius + _EdgeFeather, d);

                // Soft corona falloff (1/d^2 style but clamped)
                float corona = (1.0 - smoothstep(0.0, _CoronaRadius, d))
                             * (1.0 - disc);
                corona       = corona * corona; // sharpen falloff

                // Horizon tint blends core toward orange/red
                float3 horizonCore = lerp(_SunCoreColor.rgb,
                                          float3(1.0, 0.4, 0.1),
                                          _HorizonTint);
                float3 finalColor  = disc   * horizonCore
                                   + corona * _CoronaColor.rgb;

                float alpha = saturate(disc + corona * 0.8) * _Alpha;

                return float4(finalColor, alpha);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
