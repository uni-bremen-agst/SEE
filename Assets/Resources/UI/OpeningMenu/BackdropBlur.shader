Shader "SEE/UI/Opening Menu Backdrop Blur"
{
    Properties { _MainTex ("Texture", 2D) = "white" {} }
    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float2 _Direction;
            float4 frag(v2f_img i) : SV_Target
            {
                // Bilinear sampling combines adjacent Gaussian weights in each separable pass.
                float2 delta = _MainTex_TexelSize.xy * _Direction;
                float4 result = tex2D(_MainTex, i.uv) * 0.227027;
                result += tex2D(_MainTex, i.uv + delta * 1.384615) * 0.316216;
                result += tex2D(_MainTex, i.uv - delta * 1.384615) * 0.316216;
                result += tex2D(_MainTex, i.uv + delta * 3.230769) * 0.070270;
                result += tex2D(_MainTex, i.uv - delta * 3.230769) * 0.070270;
                return result;
            }
            ENDCG
        }
    }
}
