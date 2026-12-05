Shader "Eco-Warden/Inland Water"
{
    Properties
    {
        _ShallowColor ("Shallow water", Color) = (0.24, 0.52, 0.46, 1)
        _DeepColor ("Deep water", Color) = (0.025, 0.25, 0.32, 1)
        _SkyColor ("Sky reflection", Color) = (0.52, 0.69, 0.78, 1)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Name "Water"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half4 _SkyColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half depth : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.depth = input.color.r;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 worldXZ = input.positionWS.xz;
                float waveA = dot(worldXZ, float2(1.65, 1.06)) + _Time.y * 1.1;
                float waveB = dot(worldXZ, float2(-1.21, 1.84)) - _Time.y * 0.83;
                float waveC = dot(worldXZ, float2(3.5, 0.68)) + _Time.y * 0.64;
                half3 normal = normalize(half3(
                    0.045 * cos(waveA) - 0.026 * cos(waveB) + 0.012 * sin(waveC),
                    1,
                    0.036 * cos(waveA) + 0.040 * cos(waveB)));
                half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half fresnel = pow(1.0 - saturate(dot(normal, view)), 4);
                half3 light = GetMainLight().direction;
                half sparkle = pow(saturate(dot(normal, normalize(light + view))), 95) * 0.36;
                half3 water = lerp(_ShallowColor.rgb, _DeepColor.rgb, smoothstep(0.03, 0.78, input.depth));
                half3 color = lerp(water, _SkyColor.rgb, 0.65 * fresnel);
                color += (sin(waveA) * sin(waveB)) * 0.015 + sparkle;
                half fogFactor = InitializeInputDataFog(float4(input.positionWS, 1), 0);
                return half4(MixFog(color, fogFactor), 1);
            }
            ENDHLSL
        }
    }
}
