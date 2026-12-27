using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>商城可拥有商品的格子数据，供头像、头像框与壁纸共用。</summary>
public class ShopOwnedItemData
{
    public string CatalogType { get; }
    public int Id { get; }
    public string Name { get; }
    public string NameKey { get; }
    public Sprite Sprite { get; }
    public long PriceGold { get; }
    public DateTimeOffset? EndsAt { get; }
    public bool Owned { get; }
    public int Index { get; }

    public ShopOwnedItemData(
        int id,
        string name,
        Sprite sprite,
        long priceGold,
        DateTimeOffset? endsAt,
        bool owned,
        int index,
        string catalogType = ShopCatalogTypes.Avatar, string nameKey = null)
    {
        CatalogType = catalogType;
        Id = id;
        Name = name;
        NameKey = nameKey ?? "shop." + catalogType + "." + id.ToString("D2");
        Sprite = sprite;
        PriceGold = priceGold;
        EndsAt = endsAt;
        Owned = owned;
        Index = index;
    }
}

/// <summary>商城可拥有商品格子，头像和头像框共享带裁剪的头像组合。</summary>
public class ShopOwnedItem : MonoBehaviour, IUIPoolItem
{
    [SerializeField] Button m_BtnAll;
    [SerializeField] Image m_ImgMain;
    [SerializeField] AvatarPortraitView m_Portrait;
    [SerializeField] TextMeshProUGUI m_TxtTitle;
    [SerializeField] TextMeshProUGUI m_TxtRemainTime;
    [SerializeField] TextMeshProUGUI m_TxtValue;
    [SerializeField] GameObject m_GoOwned;

    ShopOwnedItemData m_Data;
    bool m_portraitBound;
    Action<int> m_OnSelected;

    public void ResetForPool()
    {
        m_Data = null;
        m_OnSelected = null;
        m_ImgMain.sprite = null;
        if (m_portraitBound) m_Portrait.ResetForPool();
        m_portraitBound = false;
    }

    public void SetData(ShopOwnedItemData data, Action<int> onSelected)
    {
        m_Data = data;
        m_OnSelected = onSelected;
        bool wallpaper = data.CatalogType == ShopCatalogTypes.Wallpaper;
        if (wallpaper && m_portraitBound) m_Portrait.ResetForPool();
        m_portraitBound = !wallpaper;
        m_ImgMain.gameObject.SetActive(wallpaper);
        if (wallpaper) m_ImgMain.sprite = data.Sprite;
        else
        {
            var player = AChen.Player.PlayerSession.Instance.CurrentPlayer;
            m_Portrait.SetPortrait(data.CatalogType == ShopCatalogTypes.Avatar ? data.Id : player.AvatarId.Value,
                data.CatalogType == ShopCatalogTypes.AvatarFrame ? data.Id : player.AvatarFrameId);
        }
        m_TxtTitle.Localized().SetKey(data.NameKey);
        ShopRemainingTime.Apply(m_TxtRemainTime.Localized(), data.EndsAt);
        m_TxtValue.Localized().SetKey("ui.common.gold_amount", new System.Collections.Generic.Dictionary<string, object> { ["gold"] = data.PriceGold.ToString("N0") });
        ApplyOwnState(data.Owned);
    }

    void Awake()
    {
        m_BtnAll.onClick.AddListener(OnClick);
        ApplyOwnState(false);
    }

    void OnDestroy()
    {
        m_BtnAll.onClick.RemoveListener(OnClick);
    }

    void ApplyOwnState(bool owned)
    {
        m_GoOwned.SetActive(owned);
        m_BtnAll.interactable = !owned;
    }

    void OnClick()
    {
        if (m_Data == null || m_Data.Owned) return;
        ALog.Log(
            $"商城商品点击: Id={m_Data.Id}; Name={m_Data.Name}; PriceGold={m_Data.PriceGold}.",
            ALogCategories.UI);
        m_OnSelected?.Invoke(m_Data.Index);
    }
}
