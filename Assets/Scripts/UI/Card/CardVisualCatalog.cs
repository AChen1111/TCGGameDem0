using System;
using UnityEngine;

// 这些预设只控制呈现，是否可发动、可合成或可入组仍由原业务处理。
public enum CardDisplayContext
{
    ShopPreview, DrawResult, DeckCandidate, DeckEntry, Craft, Dismantle,
    WorkshopDetail, Reward, Detail, Zoom, Battle
}

public enum CardCountMode { Hidden, VersionOwned, TotalOwned, Reward }

[Serializable]
public sealed class CardDisplayProfile
{
    public CardDisplayContext Context;
    public CardArtQuality Quality;
    public CardCountMode Count;
    public bool ShowLimit;
    public bool ShowSelection;
    public bool DimUnavailable;
    public bool ShowName;
    public bool ShowStats;
    public bool ShowVersion;
    public bool AllowInspect;

    public long Quantity(int versionOwned, int totalOwned, long reward = 0) => Count switch
    {
        CardCountMode.VersionOwned => versionOwned,
        CardCountMode.TotalOwned => totalOwned,
        CardCountMode.Reward => reward,
        _ => 0
    };
}

/// <summary>各场景共用一份材质、禁限图标、属性图标、卡框配色和显示预设。</summary>
public sealed class CardVisualCatalog : ScriptableObject
{
    [SerializeField] Material[] m_Materials;
    [SerializeField] Sprite[] m_Limits;
    [SerializeField] Sprite[] m_Attributes;
    [SerializeField] Color[] m_FrameColors;
    [SerializeField] CardDisplayProfile[] m_Profiles;

    public Material Material(int rarity) => m_Materials[rarity];
    public Sprite Limit(int limit) => m_Limits[limit];
    public Sprite Attribute(CardAttribute attribute) => m_Attributes[(int)attribute - 1];
    public Color FrameColor(CardFrame frame) => m_FrameColors[(int)frame];
    public CardDisplayProfile Profile(CardDisplayContext context)
    {
        foreach (var profile in m_Profiles)
            if (profile.Context == context) return profile;
        throw new InvalidOperationException("缺少卡面显示预设 " + context);
    }
}
