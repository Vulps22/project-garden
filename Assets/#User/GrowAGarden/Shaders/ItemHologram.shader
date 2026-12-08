// An item point's not-yet-installed look: the item's own texture and colour, tinted blue and see-through. No noise,
// scanlines or distortion. ItemPoint makes one material per original material and copies its texture and colour in.
// See docs/items.md → Item points.
Shader "GrowAGarden/ItemHologram"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _BaseColor ("Item colour", Color) = (1, 1, 1, 1)
        _Tint ("Tint", Color) = (0.45, 0.75, 1, 0.4)
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            half4 _BaseColor, _Tint;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                half3 item = tex2D(_MainTex, i.uv).rgb * _BaseColor.rgb;
                half light = dot(item, half3(0.299, 0.587, 0.114));
                half3 tinted = lerp(item, light.xxx, 0.6) * _Tint.rgb * 1.6;
                return half4(tinted, _Tint.a);
            }
            ENDCG
        }
    }
}
