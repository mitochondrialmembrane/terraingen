Shader "Custom/TerrainShader"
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
                
                // Grass parameters
                float _GrassTiling;
                
                // Snow parameters
                float _SnowHeight;
                float _SnowSlope;
                float _SnowBlend;
                float _SnowNoiseScale;
                float _SnowNoiseStrength;
                float3 _SnowColor;
                float _SnowTiling;
                
                // Rock parameters
                float _RockSlope;
                float _RockBlend;
                float _RockNoiseScale;
                float _RockNoiseStrength;
                float3 _RockColor;
                float _RockTiling;
            };

            Texture2D _TerrainTex;
            SamplerState sampler_TerrainTex;

            Texture2D _WaterTex;
            SamplerState sampler_WaterTex;

            Texture2D _SnowTex;
            SamplerState sampler_SnowTex;

            Texture2D _RockTex;
            SamplerState sampler_RockTex;

            StructuredBuffer<float3> outputVertices;
            StructuredBuffer<float3> outputNormals;
            StructuredBuffer<uint> outputTypes;
            StructuredBuffer<float3> triangleColors;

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
                bool isWater : TEXCOORD3;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float3 pos = outputVertices[v.vertexID];
                float3 normal = outputNormals[v.vertexID];
                uint type = outputTypes[v.vertexID / 3];

                o.worldPos = pos;
                o.pos = TransformObjectToHClip(pos);
                o.normal = normalize(normal);
                o.vertexID = v.vertexID;
                o.isWater = (type == 0) || (type == 2) || (type == 3);
                return o;
            }

            // Simple noise function for snow variation
            float SimpleNoise(float2 uv)
            {
                return frac(sin(dot(uv, float2(12.9898, 78.233))) * 43758.5453);
            }

            // Calculate snow factor based on height, normal, and noise
            float CalculateSnowFactor(float3 worldPos, float3 normal)
            {
                // Calculate radius from planet center (assuming center is at origin)
                float height = length(worldPos);
                float slope = 1.0 - dot(normal, normalize(worldPos)); // Slope relative to radial direction
                
                // Height-based snow factor (snow appears above certain radius)
                float heightSnow = saturate((height - _SnowHeight) / 5.0);
                
                // Slope-based snow factor (less snow on steep slopes)
                float slopeSnow = 1.0 - saturate(slope / _SnowSlope);
                
                // Combine height and slope factors
                float snowFactor = heightSnow * slopeSnow;
                
                // Add noise for natural variation
                //float2 noiseUV = worldPos.xz / _SnowNoiseScale;
                //float noise = SimpleNoise(noiseUV);
                //snowFactor *= lerp(1.0 - _SnowNoiseStrength, 1.0, noise);
                
                // Apply sharpness to the snow transition
                snowFactor = pow(snowFactor, _SnowBlend);
                
                return snowFactor;
            }

            // Calculate rock factor based on slope and noise
            float CalculateRockFactor(float3 worldPos, float3 normal)
            {
                float slope = 1.0 - dot(normal, normalize(worldPos)); // Slope relative to radial direction
                
                // Slope-based rock factor (more rock on steep slopes)
                float rockFactor = saturate((slope - _RockSlope) / 0.2);
                
                // Add noise for natural variation
                /*float2 noiseUV = worldPos.xz / _RockNoiseScale;
                float noise = SimpleNoise(noiseUV);
                rockFactor *= lerp(1.0 - _RockNoiseStrength, 1.0, noise);*/
                
                // Apply sharpness to the rock transition
                rockFactor = pow(rockFactor, _RockBlend);
                return rockFactor;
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
                float3 albedo = !i.isWater ? SampleTriplanar(_TerrainTex, sampler_TerrainTex, i.worldPos, i.normal, _GrassTiling * tileFactor) :
                                SampleTriplanar(_WaterTex, sampler_WaterTex, i.worldPos, i.normal,tileFactor);

                float3 normal = normalize(i.normal);
                float lightIntensity = max(dot(normal, normalize(_SunDirection)), 0.0);

                // Calculate snow and rock factors using the separate functions
                float snowFactor = CalculateSnowFactor(i.worldPos, normal);
                float rockFactor = CalculateRockFactor(i.worldPos, normal);
                
                // Sample textures with triplanar mapping
                float3 snowAlbedo = SampleTriplanar(_SnowTex, sampler_SnowTex, i.worldPos, normal, _SnowTiling);
                float3 rockAlbedo = SampleTriplanar(_RockTex, sampler_RockTex, i.worldPos, normal, _RockTiling);
                
                // Blend textures with color tints
                snowAlbedo *= _SnowColor;
                rockAlbedo *= _RockColor;
                
                // Create three-layer blending: grass -> rock -> snow
                // Rock overrides grass on steep slopes
                float3 grassRockBlend = lerp(albedo, rockAlbedo, rockFactor);
                
                // Snow overrides both grass and rock on high elevations with gentle slopes
                float3 finalColor = lerp(grassRockBlend, snowAlbedo, snowFactor);
                
                // Apply lighting
                float3 color = finalColor * (0.2 + 0.9 * lightIntensity); // ambient + diffuse

                uint triIndex = i.vertexID / 3;
                //color = triangleColors[triIndex];

                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }
    FallBack "Hidden/InternalErrorShader"
}
