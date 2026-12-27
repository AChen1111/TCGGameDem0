using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

/// <summary>UI卡图共享五种版本材质，异步绑定用版本号隔离复用后的旧请求。</summary>
public sealed class DeckCardView : MonoBehaviour, IUIPoolItem
{
    [SerializeField] RawImage m_Art;
    [SerializeField] CardVisualCatalog m_CardVisuals;
    readonly CardSurfaceBinding m_surface = new();
    CardDisplayContext m_context = CardDisplayContext.DeckCandidate;

    public CardArtwork Texture => m_surface.Artwork;
    public RectTransform ArtRect => m_Art.rectTransform;
    public CardVisualCatalog Visuals => m_CardVisuals;
    public CardDisplayProfile Profile => m_CardVisuals.Profile(m_context);
    public void SetContext(CardDisplayContext context) => m_context = context;
    public void SetArtVisible(bool visible) => m_surface.SetVisible(m_Art, visible);

    public void ResetForPool()
    {
        m_surface.Dispose();
        m_Art.texture = null;
        SetArtVisible(true);
    }

    public void SetTexture(CardArtwork texture, int rarity) =>
        m_surface.Retain(m_Art, m_CardVisuals, texture, rarity);

    public UniTask BindAsync(string pool, string id, int rarity, Action<bool> enableInput, CancellationToken ct) =>
        m_surface.BindAsync(m_Art, m_CardVisuals, m_context, CardAppearanceKey.ForArt(id, rarity), ct, enableInput);

    void OnDestroy() => m_surface.Dispose();
}
