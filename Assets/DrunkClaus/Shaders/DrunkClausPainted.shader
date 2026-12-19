// Шейдер для моделей из Blender: цвет берётся из раскраски по вершинам (там уже запечена окклюзия),
// сверху добавляется процедурный шум (мелкая "фактура" без единой текстуры) и холодная подсветка по контуру.
Shader "DrunkClaus/Painted"
{
    Properties
    {
        _Color ("Оттенок", Color) = (1,1,1,1)
        _Glossiness ("Глянец", Range(0,1)) = 0.12
        _Metallic ("Металл", Range(0,1)) = 0
        _Emission ("Свечение", Range(0,4)) = 0
        _DetailStrength ("Сила шума", Range(0,1)) = 0.35
        _DetailScale ("Размер шума", Float) = 6
        _RimColor ("Контурный свет", Color) = (0.35,0.5,0.9,1)
        _RimPower ("Контур: резкость", Range(0.5,8)) = 3
        _RimStrength ("Контур: сила", Range(0,1)) = 0.25
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert addshadow
        #pragma multi_compile_instancing
        #pragma target 3.0

        struct Input
        {
            float4 vcol : COLOR;
            float3 objPos;
            float3 viewDir;
            float3 worldNormal;
        };

        fixed4 _Color;
        half _Glossiness;
        half _Metallic;
        half _Emission;
        half _DetailStrength;
        half _DetailScale;
        fixed4 _RimColor;
        half _RimPower;
        half _RimStrength;

        float hash3(float3 p)
        {
            p = frac(p * 0.3183099 + 0.1);
            p *= 17.0;
            return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
        }

        float vnoise(float3 x)
        {
            float3 i = floor(x);
            float3 f = frac(x);
            f = f * f * (3.0 - 2.0 * f);
            return lerp(
                lerp(lerp(hash3(i + float3(0,0,0)), hash3(i + float3(1,0,0)), f.x),
                     lerp(hash3(i + float3(0,1,0)), hash3(i + float3(1,1,0)), f.x), f.y),
                lerp(lerp(hash3(i + float3(0,0,1)), hash3(i + float3(1,0,1)), f.x),
                     lerp(hash3(i + float3(0,1,1)), hash3(i + float3(1,1,1)), f.x), f.y),
                f.z);
        }

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.objPos = v.vertex.xyz;
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float3 p = IN.objPos * _DetailScale;
            float n = vnoise(p) * 0.6 + vnoise(p * 2.7 + 11.3) * 0.4;
            float detail = lerp(1.0, 0.55 + 0.9 * n, _DetailStrength);

            fixed3 vc = IN.vcol.rgb;
            fixed3 albedo = vc * _Color.rgb * detail;
            o.Albedo = albedo;
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = 1;

            float rim = pow(1.0 - saturate(dot(normalize(IN.viewDir), normalize(IN.worldNormal))), _RimPower);
            o.Emission = albedo * _Emission + _RimColor.rgb * rim * _RimStrength;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
