Shader "Custom/AtmosphereSky"
{
    Properties
    {
        _LightDir     ("Light Direction (world, normalized)", Vector) = (0,1,0,0)
        _InvWavelength("1 / pow(wavelength,4) (RGB)", Vector) = (5.602, 13.558, 33.1, 0)

        _InnerRadius  ("Inner Radius (planet)", Float) = 6000.0
        _OuterRadius  ("Outer Radius (atmosphere)", Float) = 6100.0

        _KrESun       ("Kr * ESun", Float) = 0.05
        _KmESun       ("Km * ESun", Float) = 0.03
        _Kr4PI        ("Kr * 4π",  Float) = 0.031416
        _Km4PI        ("Km * 4π",  Float) = 0.018850

        _Scale        ("Scale = 1 / (Outer - Inner)", Float) = 0.01
        _InvScaleDepth("1 / ScaleDepth", Float) = 4.0
        _ScaleOverScaleDepth ("Scale / ScaleDepth", Float) = 0.0025

        _G            ("Mie g (anisotropy)", Range(-0.999,0.999)) = 0.76
        _CameraDir    ("Camera Direction", Vector) = (0,0,1,0)

        _RayleighTint ("Rayleigh Tint", Color) = (0.9, 0.95, 1.05, 1)
        _MieTint      ("Mie Tint", Color)      = (1.0, 0.95, 0.9, 1)
        _Exposure     ("Exposure", Range(0.1,8)) = 1
    }

    SubShader
    {
        Tags { "RenderType"="Background" "Queue"="Background" "IgnoreProjector"="True" "RenderPipeline"="UniversalPipeline" "PreviewType"="Skybox" }
        LOD 200
        Blend One Zero
        ZWrite Off
        Cull Back

        Pass
        {
            // Skybox pass tags
            Tags { "LightMode"="ForwardBase" }

            HLSLPROGRAM
            #pragma vertex   vert
            #pragma fragment frag
            #pragma target 4.5

            #include "UnityCG.cginc"

            // ---------- Uniforms ----------
            float3 _LightDir;
            float3 _InvWavelength;

            float  _InnerRadius;
            float  _OuterRadius;

            float  _KrESun;
            float  _KmESun;
            float  _Kr4PI;
            float  _Km4PI;

            float  _Scale;
            float  _InvScaleDepth;
            float  _ScaleOverScaleDepth;

            float  _G;

            float3 _CameraDir;

            float4 _RayleighTint, _MieTint;
            float  _Exposure;

            // Derived (computed per draw in shader for convenience)
            float  innerR2() { return _InnerRadius * _InnerRadius; }
            float  outerR2() { return _OuterRadius * _OuterRadius; }
            float  g2()      { return _G * _G; }

            // ---------- Helpers (Common.cg equivalents) ----------

            // Ray-sphere entry distance to outer atmosphere (sphere centered at origin)
            float getNearIntersection(float3 rayOriginWS, float3 rayDirWS, float outerRadius2)
            {
                // Solve |o + t d|^2 = R^2
                float B = dot(rayOriginWS, rayDirWS);
                float C = dot(rayOriginWS, rayOriginWS) - outerRadius2;
                float D = B * B - C;
                if (D < 0.0) return 0.0; // no intersection; treat as 0 so we start at camera
                float t = -B - sqrt(D);
                return max(t, 0.0);
            }

            // O'Neil's "scale" helper (precomputes density integral variation with angle)
            // This variant matches the common implementation used with _InvScaleDepth and _ScaleOverScaleDepth.
            float scaleFunc(float cosAngle)
            {
                // Avoid division by zero when cosAngle ~ 1
                float x = 1.0 - cosAngle;
                // This closed form appears in O'Neil's GPU Gems code
                // Using a small epsilon to stay stable.
                const float EPS = 1e-3;
                x = max(x, EPS);
                return (_ScaleOverScaleDepth) * (1.0 - exp(-_InvScaleDepth * x)) / x;
            }

            // Rayleigh phase: 3/(16π) * (1 + cos^2)
            float3 getRayleighPhase(float cos2)
            {
                const float k = 3.0 / (16.0 * UNITY_PI);
                return float3(k * (1.0 + cos2), k * (1.0 + cos2), k * (1.0 + cos2));
            }

            // Mie phase: Henyey-Greenstein normalized
            float3 getMiePhase(float cosTheta, float g, float g2)
            {
                float denom = pow(1.0 + g2 - 2.0 * g * cosTheta, 1.5);
                float HG = (1.0 - g2) / (4.0 * UNITY_PI * denom);
                return float3(HG, HG, HG);
            }

            // ---------- I/O ----------
            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;   // v3Direction (camera -> vertex)
                float3 c0  : COLOR0;      // Rayleigh (scaled later)
                float3 c1  : COLOR1;      // Mie (scaled later)
            };

            // ---------- Parameters ----------
            static const int nSamples = 32; // sampling along view ray through atmosphere

            v2f vert (appdata v)
            {
                v2f o;

                float3 cameraPos = _WorldSpaceCameraPos;
                float3 v3PosWS   = mul(unity_ObjectToWorld, v.vertex).xyz;

                

                // Ray from camera to vertex
                float3 v3Ray = v3PosWS - cameraPos;
                float  fFar  = length(v3Ray);
                v3Ray /= max(fFar, 1e-6);


                // Intersect with outer sphere to get entry point
                float fNear = getNearIntersection(cameraPos, v3Ray, outerR2());

                // Start inside the atmosphere at entry point A
                float3 v3Start = cameraPos + v3Ray * fNear;
                fFar -= fNear;

                // Scattering offset at start
                float fStartAngle = dot(v3Ray, v3Start) / _OuterRadius;
                float fStartDepth = exp(-_InvScaleDepth);
                float fStartOffset = fStartDepth * scaleFunc(fStartAngle);

                // Sampling setup
                float  fSampleLength = fFar / nSamples;
                float  fScaledLength = fSampleLength * _Scale;
                float3 v3SampleRay   = v3Ray * fSampleLength;
                float3 v3SamplePoint = v3Start + v3SampleRay * 0.5;

                float3 v3FrontColor = 0;

                [loop]
                for (int i = 0; i < nSamples; i++)
                {
                    float fHeight     = length(v3SamplePoint);
                    float fDepth      = exp(_ScaleOverScaleDepth * (_InnerRadius - fHeight));
                    float fLightAngle = dot(normalize(_LightDir), v3SamplePoint) / max(fHeight, 1e-6);
                    float fCameraAngle= dot(v3Ray, v3SamplePoint) / max(fHeight, 1e-6);

                    float fScatter =
                        (fStartOffset + fDepth * (scaleFunc(fLightAngle) - scaleFunc(fCameraAngle)));

                    float3 v3Attenuate = exp(-fScatter * (_InvWavelength * _Kr4PI + _Km4PI));
                    v3FrontColor += v3Attenuate * (fDepth * fScaledLength);

                    v3SamplePoint += v3SampleRay;
                }

                // Output to pixel shader
                o.pos = UnityObjectToClipPos(v.vertex);

                // These get final scaling in the fragment by phase functions
                o.c0  = v3FrontColor * (_InvWavelength * _KrESun); // Rayleigh
                o.c1  = v3FrontColor * (_KmESun);                  // Mie
                o.dir = cameraPos - v3PosWS;

                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float3 L = normalize(_LightDir);
                float3 V = normalize(i.dir);
                float  fCos  = dot(L, V);
                float  fCos2 = fCos * fCos;

                //return float4(1,0,0,1);


                float3 rayleigh = getRayleighPhase(fCos2) * i.c0 * _RayleighTint.rgb;
                float3 mie      = getMiePhase(fCos, _G, g2()) * i.c1 * _MieTint.rgb;
                float3 color = (rayleigh + mie) * _Exposure;

                //return float4(rayleigh, 1);
                // Alpha as blue channel (common trick to help blending/order)
                return float4(color, color.b);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
