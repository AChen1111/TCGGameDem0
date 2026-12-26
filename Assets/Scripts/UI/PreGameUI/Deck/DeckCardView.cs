using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

/// <summary>UI卡图共享五种版本材质，异步绑定用版本号隔离复用后的旧请求。</summary>
public sealed class DeckCardView : MonoBehaviour, IUIPoolItem
{
    [SerializeField] RawImage m_Art;
    [SerializeField] Material[] m_Versions;
    int m_version;
    CardArtwork m_artwork;
    string m_pool, m_loadedArt;
    GameLanguage m_language;
    bool m_visible = true;
    bool m_ready;
    public CardArtwork Texture => m_artwork;
    public RectTransform ArtRect => m_Art.rectTransform;

    public void SetArtVisible(bool visible)
    {
        m_visible = visible;
        m_Art.enabled = visible && m_ready;
    }

    public void ResetForPool()
    {
        ++m_version;
        m_pool = m_loadedArt = null;
        m_artwork = null;
        m_Art.texture = null;
        m_ready = m_Art.enabled = false;
        m_visible = true;
    }

    public void SetTexture(CardArtwork texture, int rarity)
    {
        ++m_version;
        m_artwork = texture;
        texture.ApplyTo(m_Art);
        m_Art.material = m_Versions[rarity];
        m_ready = true;
        m_Art.enabled = m_visible;
    }

    public async UniTask BindAsync(string pool, string id, int rarity, Action<bool> enableInput, CancellationToken ct)
    {
        int version = ++m_version;
        var language = LocalizationService.CurrentLanguage;
        // 刷新选中状态不会改变卡图，无需清空后重复请求图集。
        if (m_ready && m_pool == pool && m_loadedArt == id && m_language == language)
        {
            m_Art.material = m_Versions[rarity];
            return;
        }

        enableInput(false);
        m_ready = m_Art.enabled = false;
        m_artwork = null;
        m_Art.texture = null;
        var texture = await CardPoolAddress.LoadCardArtworkAsync(pool, id).AttachExternalCancellation(ct);
        if (ct.IsCancellationRequested || version != m_version) return;
        m_language = language;
        m_pool = pool;
        m_loadedArt = id;
        SetTexture(texture, rarity);
        enableInput(true);
    }

    void OnDisable() => ++m_version;
}
