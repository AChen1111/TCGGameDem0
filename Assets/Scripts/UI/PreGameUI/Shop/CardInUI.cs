using System;
using UnityEngine;
using UnityEngine.UI;

public sealed class CardInUIData
{
    public string CardId { get; }
    public string SourcePool { get; }
    public CardArtwork Texture { get; }
    public int Index { get; }

    public CardInUIData(string cardId, string sourcePool, CardArtwork texture, int index)
    {
        CardId = cardId ?? string.Empty;
        SourcePool = sourcePool ?? string.Empty;
        Texture = texture;
        Index = index;
    }
}

public class CardInUI : MonoBehaviour
{
    [SerializeField] CardVisualCatalog m_CardVisuals;
    [SerializeField] Image m_LimitIcon;
    [SerializeField] RawImage m_RawCard;
    [SerializeField] Button m_BtnAll;

    CardInUIData m_Data;
    Action<int> m_OnSelected;

    public void ResetForPool()
    {
        m_Data = null;
        m_OnSelected = null;
        m_RawCard.texture = null;
    }

    public void SetData(CardInUIData data, Action<int> onSelected)
    {
        m_Data = data;
        m_OnSelected = onSelected;
        bool hasTexture = data != null && data.Texture != null;
        if (hasTexture)
        {
            var profile = m_CardVisuals.Profile(CardDisplayContext.ShopPreview);
            m_BtnAll.interactable = profile.AllowInspect;
            m_RawCard.material = m_CardVisuals.Material(0);
            data.Texture.ApplyTo(m_RawCard);
            CardOverlayView.BindLimit(m_LimitIcon, m_CardVisuals, profile, data.CardId);
        }
        else
        {
            m_LimitIcon.gameObject.SetActive(false);
            m_RawCard.texture = null;
        }
        m_RawCard.enabled = hasTexture;
    }

    void Awake()
    {
        m_BtnAll.onClick.AddListener(OnClicked);
    }

    void OnDestroy()
    {
        m_BtnAll.onClick.RemoveListener(OnClicked);
    }

    void OnClicked()
    {
        if (m_Data == null)
        {
            return;
        }

        m_OnSelected?.Invoke(m_Data.Index);
    }
}
