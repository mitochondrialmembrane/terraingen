Shader "Custom/WaterShader"
{
    Properties {}
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            cbuffer Params
            {
                float _BaseTileFactor;
                float _ReferenceDistance;
                float _TileFalloffPower;

                float3 _CameraPos;
                float3 _SunDirection;
            };

            Texture2D _MainTex;
            SamplerState sampler_MainTex;

            StructuredBuffer<float3> outputVertices;
            StructuredBuffer<float3> outputNormals;

            struct appdata
            {
                uint vertexID : SV_VertexID;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                uint vertexID : TEXCOORD1;
                float3 normal : TEXCOORD2;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float3 pos = outputVertices[v.vertexID];
                float3 normal = outputNormals[v.vertexID];

                o.worldPos = pos;
                o.pos = TransformObjectToHClip(pos);
                o.normal = normalize(normal);
                o.vertexID = v.vertexID;
                return o;
            }

            float3 SampleTriplanar(Texture2D tex, SamplerState samp, float3 worldPos, float3 normal, float tileFactor)
            {
                float3 blend = pow(abs(normal), 8.0);
                blend /= dot(blend, float3(1.0, 1.0, 1.0)); // Normalize weights

                float2 uvX = worldPos.zy * tileFactor;
                float2 uvY = worldPos.xz * tileFactor;
                float2 uvZ = worldPos.xy * tileFactor;

                float3 xTex = tex.Sample(samp, uvX).rgb;
                float3 yTex = tex.Sample(samp, uvY).rgb;
                float3 zTex = tex.Sample(samp, uvZ).rgb;

                return xTex * blend.x + yTex * blend.y + zTex * blend.z;
            }

            half4 frag(v2f i) : SV_Target
            {
                float distanceToCamera = max(length(_CameraPos - i.worldPos), 1e-2);
                float tileFactor = _BaseTileFactor * pow(_ReferenceDistance / distanceToCamera, _TileFalloffPower);

                float3 albedo = SampleTriplanar(_MainTex, sampler_MainTex, i.worldPos, i.normal, tileFactor);

                float3 normal = normalize(i.normal);
                float lightIntensity = max(dot(normal, normalize(_SunDirection)), 0.0);

                float3 color = albedo * (0.2 + 0.8 * lightIntensity); // ambient + diffuse
                //return half4(albedo, 1.0);

                //uint triIndex = i.vertexID / 3;
                //float3 color = triangleColors[triIndex];
                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }
    FallBack "Hidden/InternalErrorShader"
}
