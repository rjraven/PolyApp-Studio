// Puts the caption layer (rendered by the caption camera into its own transparent texture) on top of the finished,
// post-processed frame. The UI texture holds colour already multiplied by alpha: blend One / OneMinusSrcAlpha.
Shader "Hidden/PolyApp/UICompose"
{
    Properties { _MainTex ("UI", 2D) = "black" {} }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Overlay" }
        ZTest Always ZWrite Off Cull Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            fixed4 frag(v2f_img i) : SV_Target { return tex2D(_MainTex, i.uv); }
            ENDCG
        }
    }
}
