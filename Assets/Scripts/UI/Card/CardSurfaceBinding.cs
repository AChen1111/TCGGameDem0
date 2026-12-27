using System;
using System.Threading;
using AChen.Networking;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

/// <summary>卡牌标识始终使用规则卡号。图片和语言从表现目录解析，不把图集路径写进存档。</summary>
public readonly struct CardAppearanceKey
{
    public readonly string CardId;
    public readonly string ArtId;
    public readonly int Rarity;

    public CardAppearanceKey(string cardId, string artId, int rarity)
    { CardId = cardId; ArtId = artId; Rarity = rarity; }

    public static CardAppearanceKey Original(string cardId) => new(cardId, cardId, 0);
    public static CardAppearanceKey ForArt(string artId, int rarity) =>
        new(LocalGameConfiguration.DeckRules.ResolveCardId(artId), artId, rarity);

    public UniTask<CardArtwork> LoadAsync(CardDisplayProfile profile, ResourceLease lease) =>
        CardPoolAddress.LoadCardArtworkAsync(LocalGameConfiguration.CardSearch.SourcePool(ArtId), ArtId, lease, profile.Quality);

    public static string Stats(Table.CardRow row)
    {
        if ((CardKind)row.Kind != CardKind.Monster) return string.Empty;
        string attack = "ATK " + CardCatalog.FormatStat(row.Atk);
        var frame = (CardFrame)row.Frame;
        if (frame == CardFrame.Link) return "LINK " + row.Level + "\n" + attack;
        return (frame == CardFrame.Xyz ? "☆ " : "★ ") + row.Level + "\n" + attack + "\nDEF " + CardCatalog.FormatStat(row.Def);
    }
}

/// <summary>每个可复用卡面只有一份租约。数据重绑、语言切换或翻页都会让旧请求失效。</summary>
public sealed class CardSurfaceBinding : IDisposable
{
    readonly ResourceLease m_lease = new(nameof(CardSurfaceBinding));
    int m_revision;
    RawImage m_image;
    CardVisualCatalog m_visuals;
    CardAppearanceKey m_key;
    CardDisplayProfile m_profile;
    GameLanguage m_language;
    bool m_visible = true;
    bool m_bound;
    Action<bool> m_ready;
    public CardArtwork Artwork { get; private set; }

    public async UniTask BindAsync(RawImage image, CardVisualCatalog visuals, CardDisplayContext context,
        CardAppearanceKey key, CancellationToken token = default, Action<bool> ready = null)
    {
        var profile = visuals.Profile(context);
        var language = LocalizationService.CurrentLanguage;
        if (m_bound && image == m_image && m_language == language && m_key.ArtId == key.ArtId
            && m_profile.Quality == profile.Quality && image.enabled)
        {
            m_key = key;
            m_profile = profile;
            m_ready = ready;
            image.material = visuals.Material(key.Rarity);
            ready?.Invoke(true);
            return;
        }

        Dispose();
        m_image = image; m_visuals = visuals; m_key = key; m_profile = profile;
        m_ready = ready; m_language = language; m_bound = true;
        image.texture = null;
        image.enabled = false;
        m_lease.Track(image);
        LocalizationService.LanguageChanged += OnLanguageChanged;
        ready?.Invoke(false);
        int revision = m_revision;
        try
        {
            var art = await key.LoadAsync(profile, m_lease).AttachExternalCancellation(token);
            if (revision != m_revision || token.IsCancellationRequested) return;
            Artwork = art;
            art.ApplyTo(image);
            image.material = visuals.Material(m_key.Rarity);
            image.enabled = m_visible;
            ready?.Invoke(true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || revision != m_revision) { }
    }

    void OnLanguageChanged()
    {
        if (m_bound && LocalizationService.CurrentLanguage != m_language)
            BindAsync(m_image, m_visuals, m_profile.Context, m_key, default, m_ready).Forget();
    }

    public void ChangeMaterial(int rarity)
    {
        m_key = new CardAppearanceKey(m_key.CardId, m_key.ArtId, rarity);
        m_image.material = m_visuals.Material(rarity);
    }

    public void SetVisible(RawImage image, bool visible)
    {
        m_visible = visible;
        image.enabled = visible && Artwork != null;
    }

    // 拖动、飞入卡组时沿用已加载的图集页，动画本身有独立的生命周期。
    public void Retain(RawImage image, CardVisualCatalog visuals, CardArtwork art, int rarity)
    {
        Dispose();
        m_lease.Track(image);
        art.Retain(m_lease);
        Artwork = art;
        art.ApplyTo(image);
        image.material = visuals.Material(rarity);
        image.enabled = m_visible;
    }

    public void Dispose()
    {
        ++m_revision;
        if (m_bound) LocalizationService.LanguageChanged -= OnLanguageChanged;
        m_bound = false;
        m_ready = null;
        Artwork = null;
        m_lease.Dispose();
    }
}

public static class CardOverlayView
{
    public static void BindLimit(Image icon, CardVisualCatalog visuals, CardDisplayProfile profile, string cardId)
    {
        int limit = LocalGameConfiguration.DeckRules.GetMaxCopies(cardId);
        bool show = profile.ShowLimit && limit < 3;
        icon.gameObject.SetActive(show);
        if (show) icon.sprite = visuals.Limit(limit);
    }

    public static void BindState(Image dim, GameObject selected, CardDisplayProfile profile, long owned, bool isSelected)
    {
        dim.enabled = profile.DimUnavailable && owned == 0;
        selected.SetActive(profile.ShowSelection && isSelected);
    }
}
