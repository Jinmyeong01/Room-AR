Shader "Hidden/RoomAR/RegisteredFurniturePreview"
{
    SubShader
    {
        Pass
        {
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4x4 _PreviewTransform;
            float4 _NormalScale;
            float4 _PreviewSwatch;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 normal : TEXCOORD0;
            };

            Varyings vert(appdata_base input)
            {
                Varyings output;
                output.position = mul(_PreviewTransform, input.vertex);
                output.normal = input.normal * _NormalScale.xyz;
                return output;
            }

            fixed4 frag(Varyings input) : SV_Target
            {
                float3 normal = normalize(input.normal);
                if (dot(normal, float3(.491, .375, -.786)) < 0) normal = -normal;
                float light = .55 + .7 * saturate(dot(normal, float3(-.35, .84, -.42)));
                if (_PreviewSwatch.w > .5) light = .38 + .50 * light;
                half3 color = _PreviewSwatch.rgb * light;
                #ifndef UNITY_COLORSPACE_GAMMA
                    color = GammaToLinearSpace(color);
                #endif
                return fixed4(color, 1);
            }
            ENDCG
        }
    }
}
