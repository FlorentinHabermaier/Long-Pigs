Shader "Custom/BlurEdges"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _BlurStrength ("Blur Strength", Range(0, 1)) = 0.5
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            struct appdata_t
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float2 uv : TEXCOORD0;
                float4 vertex : SV_POSITION;
            };

            sampler2D _MainTex;
            float _BlurStrength;

            // MVP-Matrix als Uniform
            float4x4 _MVPMatrix;

            float4 UnityObjectToClipPos(float4 vertex)
            {
                return mul(_MVPMatrix, vertex);
            }

            v2f vert (appdata_t v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float2 uv = i.uv;
                float2 center = float2(0.5, 0.5);
                float dist = distance(uv, center);

                float blurFactor = smoothstep(0.4, 0.8, dist) * _BlurStrength;

                float4 color = tex2D(_MainTex, uv);
                float4 blurredColor = tex2D(_MainTex, uv + blurFactor * 0.01);

                return lerp(color, blurredColor, blurFactor);
            }
            ENDHLSL
        }
    }
}