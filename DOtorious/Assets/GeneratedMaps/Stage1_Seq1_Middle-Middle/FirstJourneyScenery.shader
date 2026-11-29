Shader "Sprites/First Journey Scenery"
{
    Properties
    {
        [PerRendererData] _MainTex("Sprite Texture", 2D) = "white" {}
        _Color("Tint", Color) = (1,1,1,1)
        [MaterialToggle] PixelSnap("Pixel snap", Float) = 0
        [HideInInspector] _RendererColor("Renderer color", Color) = (1,1,1,1)
        [HideInInspector] _Flip("Flip", Vector) = (1,1,1,1)
        [PerRendererData] _AlphaTex("External alpha", 2D) = "white" {}
        [PerRendererData] _EnableExternalAlpha("Enable external alpha", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "CanUseSpriteAtlas"="False" }
        Cull Off Lighting Off ZWrite Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex SpriteVert
            #pragma fragment SceneryFrag
            #pragma target 2.0
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ PIXELSNAP_ON
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
            #include "UnitySprites.cginc"
            fixed4 SceneryFrag(v2f input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 leftBottom = smoothstep(float2(0,0.015),float2(0.15,0.30),uv);
                float2 rightTop = smoothstep(float2(0,0.01),float2(0.15,0.18),1-uv);
                return SpriteFrag(input) * (leftBottom.x * leftBottom.y * rightTop.x * rightTop.y);
            }
            ENDCG
        }
    }
}