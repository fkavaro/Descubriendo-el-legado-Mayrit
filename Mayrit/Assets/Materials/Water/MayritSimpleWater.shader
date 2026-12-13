// Agua simple para URP (sustituye al sistema de agua de HDRP, que no existe en URP).
// Transparente, sin texturas: normales procedurales animadas, fresnel, reflejo del entorno (skybox / Reflection Probe)
// y brillo especular de la luz principal. Compatible con SRP Batcher y Forward / Forward+.
Shader "Mayrit/Simple Water"
{
    Properties
    {
        _ShallowColor ("Shallow Color", Color) = (0.20, 0.45, 0.45, 0.55)
        _DeepColor ("Deep Color", Color) = (0.03, 0.15, 0.22, 0.85)
        _Smoothness ("Smoothness", Range(0, 1)) = 0.9
        _FresnelPower ("Fresnel Power", Range(0.5, 8)) = 3
        _ReflectionStrength ("Reflection Strength", Range(0, 1)) = 0.8
        _SpecularStrength ("Specular Strength", Range(0, 4)) = 1.5
        _WaveScale ("Wave Scale", Float) = 0.35
        _WaveStrength ("Wave Strength", Range(0, 2)) = 0.6
        _FlowSpeed ("Flow Speed", Float) = 0.25
        _FlowDirection ("Flow Direction (X, Z)", Vector) = (1, 0, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half _Smoothness;
                half _FresnelPower;
                half _ReflectionStrength;
                half _SpecularStrength;
                float _WaveScale;
                half _WaveStrength;
                float _FlowSpeed;
                float4 _FlowDirection;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half fogFactor : TEXCOORD2;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float a = Hash21(i);
                float b = Hash21(i + float2(1, 0));
                float c = Hash21(i + float2(0, 1));
                float d = Hash21(i + float2(1, 1));
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float WaveHeight(float2 p, float2 flow)
            {
                float h = ValueNoise(p * _WaveScale + flow) * 0.6;
                h += ValueNoise(p * _WaveScale * 2.3 - flow * 1.3) * 0.4;
                return h;
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs nrm = GetVertexNormalInputs(input.normalOS);
                output.positionCS = pos.positionCS;
                output.positionWS = pos.positionWS;
                output.normalWS = nrm.normalWS;
                output.fogFactor = ComputeFogFactor(pos.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 dir = _FlowDirection.xy;
                dir = dot(dir, dir) > 0.0001 ? normalize(dir) : float2(1, 0);
                float2 flow = dir * (_Time.y * _FlowSpeed);

                float2 p = input.positionWS.xz;
                float h = WaveHeight(p, flow);
                const float eps = 0.05;
                float hx = WaveHeight(p + float2(eps, 0), flow);
                float hz = WaveHeight(p + float2(0, eps), flow);
                float2 grad = float2(hx - h, hz - h) / eps;

                float3 baseN = normalize(input.normalWS);
                // Si la malla se ve desde abajo, se invierte la normal para iluminarla igual.
                float3 V = normalize(GetWorldSpaceViewDir(input.positionWS));
                baseN *= (dot(baseN, V) < 0.0) ? -1.0 : 1.0;
                float3 N = normalize(baseN + float3(-grad.x, 0, -grad.y) * (_WaveStrength * 0.15));

                float NdotV = saturate(dot(N, V));
                half fresnel = pow(1.0h - NdotV, _FresnelPower);

                Light mainLight = GetMainLight();
                float3 L = mainLight.direction;

                half3 baseColor = lerp(_ShallowColor.rgb, _DeepColor.rgb, saturate(h));
                half3 ambient = SampleSH(N);
                half3 diffuse = baseColor * (mainLight.color * saturate(dot(N, L)) * 0.6h + ambient);

                float3 H = normalize(L + V);
                float specPower = exp2(10.0 * _Smoothness + 1.0);
                half3 specular = mainLight.color * (pow(saturate(dot(N, H)), specPower) * _SpecularStrength);

                float3 R = reflect(-V, N);
                float mip = (1.0 - _Smoothness) * 6.0;
                half4 encoded = SAMPLE_TEXTURECUBE_LOD(unity_SpecCube0, samplerunity_SpecCube0, R, mip);
                half3 reflection = DecodeHDREnvironment(encoded, unity_SpecCube0_HDR);

                half3 color = diffuse + reflection * (fresnel * _ReflectionStrength) + specular;
                half alpha = saturate(lerp(_ShallowColor.a, _DeepColor.a, saturate(h)) + fresnel * 0.3h + dot(specular, half3(0.33h, 0.33h, 0.33h)));

                color = MixFog(color, input.fogFactor);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
