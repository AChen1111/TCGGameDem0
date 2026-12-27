using System;
using AChen.Player;
using AChen.Networking;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public readonly struct WorkshopCardData
{
    public readonly string CardId, SourcePool;
    public readonly int NormalOwned, TotalOwned;
    public readonly bool Dismantle;
    public WorkshopCardData(string id, string pool, int normal, int total, bool dismantle)
    { CardId = id; SourcePool = pool; NormalOwned = normal; TotalOwned = total; Dismantle = dismantle; }
}

public sealed class CardWorkshopItem : MonoBehaviour
{
    [SerializeField] RawImage m_Card;
    [SerializeField] CardVisualCatalog m_CardVisuals;
    [SerializeField] Image m_LimitIcon;
    [SerializeField] LocalizedText m_CardName;
    [SerializeField] LocalizedText m_Owned;
    [SerializeField] Image m_Dim;
    [SerializeField] GameObject m_Selected;
    [SerializeField] Button m_Select;
    Action<int> m_onSelected;
    int m_index;
    readonly CardSurfaceBinding m_surface = new();
    void Awake() => m_Select.onClick.AddListener(Select);
    void OnDestroy() => m_surface.Dispose();
    void Select() => m_onSelected(m_index);
    public void ResetForPool()
    {
        m_onSelected = null;
        m_index = -1;
        m_surface.Dispose();
        m_Card.texture = null;
    }

    public void Bind(WorkshopCardData card, int index, bool selected, Action<int> onSelected)
    {
        m_index = index; m_onSelected = onSelected;
        var context = card.Dismantle ? CardDisplayContext.Dismantle : CardDisplayContext.Craft;
        var profile = m_CardVisuals.Profile(context);
        var stock = PlayerSession.Instance.Inventory.Get(card.CardId);
        var appearance = card.Dismantle
            ? new CardAppearanceKey(card.CardId, PlayerSession.Instance.Inventory.PreferredArt(card.CardId), stock.FirstRarity)
            : CardAppearanceKey.Original(card.CardId);
        m_CardName.gameObject.SetActive(profile.ShowName);
        m_CardName.SetKey("card." + card.CardId + ".name");
        m_Owned.gameObject.SetActive(profile.Count != CardCountMode.Hidden);
        var count = profile.Quantity(stock.Counts[appearance.Rarity], card.TotalOwned);
        string ownedKey = profile.ShowLimit ? "ui.workshop.owned_and_limit"
            : profile.Count == CardCountMode.TotalOwned ? "ui.workshop.owned_total" : "ui.workshop.owned_normal";
        m_Owned.SetKey(ownedKey,
            new System.Collections.Generic.Dictionary<string, object> { ["count"] = count,
                ["limit"] = new LocalizedMessage("ui.workshop.limit." + LocalGameConfiguration.DeckRules.GetMaxCopies(card.CardId)) });
        CardOverlayView.BindState(m_Dim, m_Selected, profile, count, selected);
        CardOverlayView.BindLimit(m_LimitIcon, m_CardVisuals, profile, card.CardId);
        m_surface.BindAsync(m_Card, m_CardVisuals, context, appearance).Forget();
    }
}
