Shader "Sprites/First Journey Terrain"
{
    Properties
    {
        [PerRendererData] _MainTex("Sprite Texture", 2D) = "white" {}
        _RockTex("Root and rock face", 2D) = "white" {}
        _Color("Tint", Color) = (1,1,1,1)
        _RockTint("Rock tint", Color) = (0.72,0.83,0.94,1)
        _DetailRegion("Detail region: min X, max X, max Y, fade", Vector) = (0,32.5,17,0.7)
        _BoundaryRegion("Forest boundary: min X, max X, min Y, max Y", Vector) = (86,100,17.8,31)
        _MinimumOriginY("Campaign instance minimum origin height", Float) = 8
        _HideOutsideCampaign("Hide decorative rim outside campaign", Float) = 0
        _NaturalEdges("Natural campaign cut-face alpha", Float) = 1
        [MaterialToggle] PixelSnap("Pixel snap", Float) = 0
        [HideInInspector] _RendererColor("Renderer color", Color) = (1,1,1,1)
        [HideInInspector] _Flip("Flip", Vector) = (1,1,1,1)
        [PerRendererData] _AlphaTex("External alpha", 2D) = "white" {}
        [PerRendererData] _EnableExternalAlpha("Enable external alpha", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "CanUseSpriteAtlas"="False" "DisableBatching"="True" }
        Cull Off Lighting Off ZWrite Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex TerrainVert
            #pragma fragment TerrainFrag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ PIXELSNAP_ON
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
            #include "UnitySprites.cginc"
            sampler2D _RockTex;
            float4 _MainTex_TexelSize, _DetailRegion, _BoundaryRegion;
            float _MinimumOriginY, _HideOutsideCampaign, _NaturalEdges;
            fixed4 _RockTint;
            struct terrain_v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                float2 world : TEXCOORD1;
                float campaignInstance : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            terrain_v2f TerrainVert(appdata_t input)
            {
                terrain_v2f output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                input.vertex = UnityFlipSprite(input.vertex, _Flip);
                output.vertex = UnityObjectToClipPos(input.vertex);
                output.texcoord = input.texcoord;
                output.color = input.color * _Color * _RendererColor;
                output.world = mul(unity_ObjectToWorld, input.vertex).xy;
                output.campaignInstance = step(_MinimumOriginY, unity_ObjectToWorld._m13);
                #ifdef PIXELSNAP_ON
                output.vertex = UnityPixelSnap(output.vertex);
                #endif
                return output;
            }
            fixed4 TerrainFrag(terrain_v2f input) : SV_Target
            {
                fixed4 original = SampleSpriteTexture(input.texcoord);
                float fade = max(.01, _DetailRegion.w);
                float region = smoothstep(_DetailRegion.x, _DetailRegion.x + fade, input.world.x)
                    * (1 - smoothstep(_DetailRegion.y - fade, _DetailRegion.y, input.world.x))
                    * (1 - smoothstep(_DetailRegion.z - fade, _DetailRegion.z, input.world.y))
                    * input.campaignInstance;
                float boundary = smoothstep(_BoundaryRegion.x, _BoundaryRegion.x + fade, input.world.x)
                    * (1 - smoothstep(_BoundaryRegion.y - fade, _BoundaryRegion.y, input.world.x))
                    * smoothstep(_BoundaryRegion.z, _BoundaryRegion.z + fade, input.world.y)
                    * (1 - smoothstep(_BoundaryRegion.w - fade, _BoundaryRegion.w, input.world.y))
                    * input.campaignInstance;
                region = max(region, boundary);
                // Keep the painted snow and supporting ledge. Only the old dark fill
                // uses the existing cave artwork; geometry and collision stay authored.
                float luminance = dot(original.rgb, float3(.2126,.7152,.0722));
                float interior = (1 - smoothstep(.12,.32,luminance)) * region;
                float2 rockUV = abs(frac(input.world / float2(28,15.75)) * 2 - 1);
                fixed3 rock = tex2D(_RockTex, rockUV).rgb * _RockTint.rgb;
                original.rgb = lerp(original.rgb, rock, interior);
                // Continue the cave face through the underground passages in both tiles.
                // Keep their bright painted rims and the original collision silhouette.
                float tunnel = smoothstep(29.1,30.4,input.world.x)
                    * max(smoothstep(100,102,input.world.x), 1-smoothstep(15.5,17,input.world.y))
                    * input.campaignInstance * _NaturalEdges;
                float fill = tunnel * (1-smoothstep(.11,.235,luminance));
                float2 stoneUV = input.world * float2(.047,.077);
                stoneUV += float2(.12,.31) + .036 * sin(input.world.yx * float2(1.07,.57));
                fixed3 stone = tex2D(_RockTex,abs(frac(stoneUV * .5)*2-1)).rgb;
                original.rgb = lerp(original.rgb,stone * _RockTint.rgb * .87,fill);
                // Erode only the dark underside and side fill, never the walking surface.
                // Sampling the sprite keeps thin platforms and painted edges intact.
                if (fill > .01)
                {
                    float2 pixel = _MainTex_TexelSize.xy;
                    float2 uv = input.texcoord;
                    float2 w = input.world;
                    float leftRight = 7 + 3.5*sin(w.y*3.31+w.x*.4) + 2.1*sin(w.y*8.72);
                    float bottom = 7 + 3.8*sin(w.x*3.75) + 2.3*sin(w.x*8.4+w.y);
                    float roof = SampleSpriteTexture(uv+float2(0,pixel.y*16)).a;
                    float solid = SampleSpriteTexture(uv-float2(0,pixel.y*bottom)).a
                        * SampleSpriteTexture(uv+float2(pixel.x*leftRight,0)).a
                        * SampleSpriteTexture(uv-float2(pixel.x*leftRight,0)).a;
                    float trim = smoothstep(.18,.65,roof) * tunnel;
                    // Avoid fine residual outlines in the semi-transparent outer texels.
                    solid = smoothstep(.2,.8,solid);
                    original.a *= lerp(1,solid,trim);
                    float lip = SampleSpriteTexture(uv-float2(0,pixel.y*(bottom+3))).a;
                    original.rgb *= 1 - .33*(1-lip)*trim;
                }
                // Keep one snowy walking rim (the upper 0.1 m). The baked repeating
                // snow-tile sides beneath it become the same continuous rock/soil face.
                // Both intervals fade at their ends and affect only the campaign instance.
                float landingFloor = smoothstep(14,15.2,input.world.x)
                    * (1-smoothstep(30.8,32,input.world.x))
                    * (1-smoothstep(3.32,3.62917,input.world.y));
                float boundaryFloor = smoothstep(83.5,85,input.world.x)
                    * (1-smoothstep(92.5,94,input.world.x))
                    * smoothstep(17.55,17.85,input.world.y)
                    * (1-smoothstep(18.57,18.87917,input.world.y));
                float soilFace = max(landingFloor,boundaryFloor)
                    * input.campaignInstance * _NaturalEdges;
                original.rgb = lerp(original.rgb,rock * .78,soilFace);
                // In the prologue the east cedar stands on the village path. Continue
                // the nearby painted snow under its roots instead of exposing the two
                // vertical tile edges baked into the west map. Keep the original alpha.
                float villageBank = smoothstep(79.5,79.95,input.world.x)
                    * (1-smoothstep(82.4,83.1,input.world.x))
                    * (1-step(1.13,input.world.y))
                    * (1-input.campaignInstance) * _NaturalEdges;
                if (villageBank > .001)
                {
                    float2 snowUV = input.texcoord - float2(3.5 * 48 / 8192,0);
                    original.rgb = lerp(original.rgb,SampleSpriteTexture(snowUV).rgb,villageBank);
                }
                // The landing chamber corner is an authored solid at x19.458/y5.833.
                // Weather its visual face inward only; the top walkway and all colliders
                // keep their exact layout. Long and short rock curves avoid a cut rectangle.
                float sideDepth = 19.45833 - input.world.x;
                float roofDepth = input.world.y - 5.83333;
                float sideCut = .43 + .19 * sin(input.world.y * 2.1)
                    + .11 * sin(input.world.y * 5.5 + .8);
                float roofCut = .43 + .18 * sin(input.world.x * 1.8)
                    + .12 * sin(input.world.x * 4.6 + 1.2);
                float a = sideDepth - sideCut;
                float b = roofDepth - roofCut;
                float h = saturate((.65 - abs(a-b)) / .65);
                float rockDepth = min(a,b) - h*h * .1625;
                float chamber = (1-smoothstep(19.6,20.2,input.world.x))
                    * smoothstep(4.6,5.4,input.world.y)
                    * (1-smoothstep(16.2,17.1,input.world.y))
                    * input.campaignInstance * _NaturalEdges;
                original.a *= lerp(1,smoothstep(0,.20,rockDepth),chamber);
                // The complete cedar/buttress artwork now supplies this surface boundary.
                // Clear only its old opaque rectangular face, above the untouched snow floor.
                float forestFace = smoothstep(87.95,88.08,input.world.x)
                    * (1-smoothstep(99,100,input.world.x))
                    * smoothstep(18.98,19.12,input.world.y)
                    * input.campaignInstance * _NaturalEdges;
                original.a *= 1-forestFace;
                original.a *= lerp(1, input.campaignInstance, _HideOutsideCampaign);
                original *= input.color;
                original.rgb *= original.a;
                return original;
            }
            ENDCG
        }
    }
    Fallback "Sprites/Default"
}
