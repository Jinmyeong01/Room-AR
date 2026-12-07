Shader "Room AR/Furniture Selection"
{
    Properties {
        [HideInInspector] _ColorMask("Color Mask", Float) = 15
        [HideInInspector] _StencilTest("Stencil Test", Float) = 8
        [HideInInspector] _StencilPass("Stencil Pass", Float) = 0
        [HideInInspector] _OutlineOffset("Pixel Offset", Vector) = (0,0,0,0)
        _OutlineColor("Selection", Color) = (0.04,0.84,0.36,1)
    }
    SubShader {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            ColorMask [_ColorMask]
            Stencil { Ref 1 ReadMask 1 WriteMask 1 Comp [_StencilTest] Pass [_StencilPass] }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _OutlineOffset;
                half4 _OutlineColor;
            CBUFFER_END
            struct Attributes {
                float3 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes v) {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS);
                o.positionCS.xy += _OutlineOffset.xy * (2.0 / _ScaledScreenParams.xy) * o.positionCS.w;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return _OutlineColor;
            }
            ENDHLSL
        }
    }
}
