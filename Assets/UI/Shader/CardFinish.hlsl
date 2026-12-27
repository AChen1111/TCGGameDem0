#ifndef TCG_CARD_FINISH_INCLUDED
#define TCG_CARD_FINISH_INCLUDED

// UI 和场上卡牌都用单卡局部 UV，镜碎偏移只在当前卡图的半像素内边界采样。
float CardFinishHash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
half3 ApplyCardFinish(half3 art, float rarity, float2 uv, float4 rect, float2 texel)
{
    if (rarity < .5) return art;
    float time = _Time.y;
    float sweep = pow(saturate(1 - abs(uv.x + uv.y * .35 - (frac(time * .19) * 1.75 - .2)) / .18), 2.8);
    if (rarity < 1.5)
    {
        float t = uv.x * 5 + uv.y * 1.75 + time * .2;
        float3 rainbow = .5 + .5 * cos(6.2831853 * (t + float3(0, .33, .67)));
        float stripe = saturate(.35 + .65 * sin((uv.x * 2.2 + uv.y * .8 + time * .15) * 6.2831853));
        art = lerp(art, art * .65 + rainbow * .9, .4 * (stripe * .65 + sweep * .5));
        art += rainbow * sweep * .16;
    }
    else if (rarity < 2.5)
    {
        float2 grid = floor(uv * 8);
        float2 offset = float2(CardFinishHash(grid), CardFinishHash(grid + 17.13)) * 2 - 1;
        float2 f = frac(uv * 8) - .5;
        float crack = pow(1 - saturate(min(abs(f.x), abs(f.y)) * 16), 10);
        float2 inset = .5 * texel / rect.zw;
        float2 distorted = clamp(uv + offset * .014, inset, 1 - inset);
        art = TCG_SAMPLE_ART(rect.xy + distorted * rect.zw).rgb;
        art = lerp(art, art * 1.2 + .1, crack * .5);
        art += sweep * (.07 + CardFinishHash(grid) * .13);
    }
    else
    {
        float edge = 1 - smoothstep(0, .035, min(min(uv.x, 1 - uv.x), min(uv.y, 1 - uv.y)));
        float3 gold = float3(1.45, 1.02, .32);
        art = lerp(art, gold, edge * .85);
        art += gold * sweep * (.1 + edge * .3);
        if (rarity > 3.5)
        {
            float4 n = TCG_SAMPLE_NOISE(uv * 3.2);
            float grain = pow(saturate((frac(n.r * 17.27 + n.g * 9.13 + n.b * 5.41) - .87) * 12), 2);
            float glitter = grain * (.65 + .5 * sin(time * 2.2 + CardFinishHash(floor(uv * 150)) * 20));
            art = lerp(art, gold * 1.3, saturate(glitter * .65));
        }
    }
    return art;
}
#endif
