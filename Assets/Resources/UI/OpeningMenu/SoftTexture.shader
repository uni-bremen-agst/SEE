Shader "SEE/UI/Opening Menu Soft Texture"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _BlurRadius ("Blur in texture pixels", Float) = 0
        _EdgeWidth ("Soft edge in texture pixels", Float) = 0
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 vertex : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; float4 world : TEXCOORD1; };
            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float4 _ClipRect;
            float _BlurRadius;
            float _EdgeWidth;
            v2f vert(appdata v)
            {
                v2f o;
                o.world = v.vertex;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }
            // Weight RGB by coverage before filtering transparent model pixels.
            float4 samplePremultiplied(float2 uv)
            {
                float4 value = tex2D(_MainTex, saturate(uv));
                value.rgb *= value.a;
                return value;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                float2 edge = min(i.uv, 1 - i.uv) / abs(_MainTex_TexelSize.xy);
                float fade = _EdgeWidth > 0 ? smoothstep(0, _EdgeWidth, min(edge.x, edge.y)) : 1;
                float radius = _BlurRadius * (_EdgeWidth > 0 ? 1 - fade : 1);
                float4 result;
                UNITY_BRANCH
                if (radius > 0)
                {
                    float2 delta = _MainTex_TexelSize.xy * radius;
                    result = samplePremultiplied(i.uv) * 4;
                    result += samplePremultiplied(i.uv + float2(delta.x, 0)) * 2;
                    result += samplePremultiplied(i.uv - float2(delta.x, 0)) * 2;
                    result += samplePremultiplied(i.uv + float2(0, delta.y)) * 2;
                    result += samplePremultiplied(i.uv - float2(0, delta.y)) * 2;
                    result += samplePremultiplied(i.uv + delta);
                    result += samplePremultiplied(i.uv - delta);
                    result += samplePremultiplied(i.uv + float2(delta.x, -delta.y));
                    result += samplePremultiplied(i.uv + float2(-delta.x, delta.y));
                    result /= 16;
                    result.rgb /= max(result.a, 0.0001);
                }
                else
                {
                    result = tex2D(_MainTex, saturate(i.uv));
                }
                result *= i.color;
                result.a *= fade;
                #ifdef UNITY_UI_CLIP_RECT
                result.a *= UnityGet2DClipping(i.world.xy, _ClipRect);
                #endif
                return result;
            }
            ENDCG
        }
    }
}
