Shader "Hidden/TCG/AvatarAtlasComposite"
{
    Properties
    {
        _Avatar ("Avatar", 2D) = "white" {}
        _Frame ("Frame", 2D) = "black" {}
        _Mask ("Mask", 2D) = "white" {}
    }

    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always Blend Off
            CGPROGRAM
            #pragma target 3.5
            #pragma editor_sync_compilation
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            sampler2D _Avatar, _Frame, _Mask;
            float4 _Cell;      // 整格左下角 UV、格子边长、内容区占比
            float4 _Scale;     // xy 头像居中铺满，zw 框和遮罩左上对齐等比缩放

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(uint vertex : SV_VertexID)
            {
                const float2 corners[6] = {
                    float2(0,0), float2(1,0), float2(1,1),
                    float2(1,1), float2(0,1), float2(0,0)
                };
                float2 corner = corners[vertex];
                Varyings output;
                output.position = float4((_Cell.xy + corner * _Cell.z) * 2 - 1, 0, 1);
                #if UNITY_UV_STARTS_AT_TOP
                    output.position.y = -output.position.y;
                #endif
                output.uv = (corner - 0.5) / _Cell.w + 0.5;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // 每次写满整格，四周延展当前图像边缘，避免双线性过滤采到旧内容。
                float2 uv = saturate(input.uv);
                float2 avatarUV = (uv - 0.5) * _Scale.xy + 0.5;
                float2 frameUV = (uv - float2(0, 1)) * _Scale.zw + float2(0, 1);
                half inside = step(frameUV.x, 1.0) * step(0.0, frameUV.y);
                half4 avatar = tex2D(_Avatar, avatarUV);
                half4 frame = tex2D(_Frame, saturate(frameUV));
                half mask = tex2D(_Mask, saturate(frameUV)).a;

                // 对齐 uGUI Mask 的 alpha clip。框覆盖头像，输出留给 RawImage 的直通 alpha。
                half weight = avatar.a * step(0.001h, mask) * (1 - frame.a);
                half alpha = frame.a + weight;
                half3 rgb = (frame.rgb * frame.a + avatar.rgb * weight) / max(alpha, 0.0001h);
                return half4(rgb, alpha * inside);
            }
            ENDCG
        }
    }
}
