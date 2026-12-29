Shader "Sprites/Dotorious Close Combat"
{
    Properties
    {
        [PerRendererData] _MainTex("Sprite Texture", 2D) = "white" {}
        _Color("Tint", Color) = (1,1,1,1)
        [HideInInspector] _RendererColor("Renderer color", Color) = (1,1,1,1)
        [HideInInspector] _Flip("Flip", Vector) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "CanUseSpriteAtlas"="True" }
        Cull Off Lighting Off ZWrite Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex SpriteVert
            #pragma fragment Edge
            #pragma target 3.0
            #include "UnitySprites.cginc"

            // Trace the inner silhouette. The screen-space derivatives follow
            // the animated sprite and stay thin at different camera distances.
            fixed4 Edge(v2f input) : SV_Target
            {
                float2 uv = input.texcoord;
                float radius = clamp(_ScreenParams.y / 355, 1.35, 4.5);
                float2 x = ddx(uv) * radius;
                float2 y = ddy(uv) * radius;
                fixed center = tex2D(_MainTex, uv).a;
                fixed top = tex2D(_MainTex, uv + y).a;
                fixed bottom = tex2D(_MainTex, uv - y).a;
                fixed left = tex2D(_MainTex, uv - x).a;
                fixed right = tex2D(_MainTex, uv + x).a;
                fixed border = saturate(center - min(min(left, right), min(top, bottom)));
                fixed a = input.color.a * center * border;
                return fixed4(input.color.rgb * a, a);
            }
            ENDCG
        }
    }
}

