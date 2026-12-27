Shader "TCG/UI/DeckCardFoil"
{
    Properties
    {
        [PerRendererData] _MainTex ("Card Art", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Rarity ("Version", Float) = 0
        _GoldNoiseMap ("Gold Noise", 2D) = "gray" {}
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            struct appdata { float4 vertex:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float2 localUv:TEXCOORD1; float4 atlasRect:TEXCOORD2; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 vertex:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float2 localUv:TEXCOORD1; float4 atlasRect:TEXCOORD2; float4 mask:TEXCOORD3; UNITY_VERTEX_OUTPUT_STEREO };
            sampler2D _MainTex, _GoldNoiseMap;
            float4 _Color, _ClipRect, _TextureSampleAdd, _MainTex_TexelSize;
            float _Rarity, _UIMaskSoftnessX, _UIMaskSoftnessY;
            v2f vert(appdata v)
            {
                v2f o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex = UnityObjectToClipPos(v.vertex); o.uv=v.uv; o.color=v.color*_Color;
                o.localUv=v.localUv; o.atlasRect=v.atlasRect;
                float2 pixelSize=o.vertex.w / abs(mul((float2x2)UNITY_MATRIX_P, _ScreenParams.xy));
                float4 rect=clamp(_ClipRect,-2e10,2e10);
                o.mask=float4(v.vertex.xy*2-rect.xy-rect.zw, .25/(.25*float2(_UIMaskSoftnessX,_UIMaskSoftnessY)+abs(pixelSize)));
                return o;
            }
            #define TCG_SAMPLE_ART(coord) tex2D(_MainTex, coord)
            #define TCG_SAMPLE_NOISE(coord) tex2D(_GoldNoiseMap, coord)
            #include "CardFinish.hlsl"
            half4 frag(v2f i):SV_Target
            {
                half4 art=tex2D(_MainTex,i.uv)+_TextureSampleAdd;
                art.rgb = ApplyCardFinish(art.rgb, _Rarity, i.localUv, i.atlasRect, _MainTex_TexelSize.xy);
                art*=i.color;
                #ifdef UNITY_UI_CLIP_RECT
                float2 m=saturate((_ClipRect.zw-_ClipRect.xy-abs(i.mask.xy))*i.mask.zw);
                art.a*=m.x*m.y;
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(art.a-.001);
                #endif
                return art;
            }
            ENDCG
        }
    }
}
