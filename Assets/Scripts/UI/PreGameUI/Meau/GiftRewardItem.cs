using System;
using AChen.Networking;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>礼包奖励格: 金币图或卡图 + 右下角数量.</summary>
public class GiftRewardItem : MonoBehaviour
{
    [SerializeField] Image m_ImgGold;
    [SerializeField] RawImage m_ImgCard;
    [SerializeField] TMP_Text m_TxtCount;

    [SerializeField] CardVisualCatalog m_CardVisuals;
    [SerializeField] Button m_Inspect;
    readonly CardSurfaceBinding m_surface = new();
    Action m_inspect;
    void Awake() => m_Inspect.onClick.AddListener(() => m_inspect());
    void OnDestroy() => m_surface.Dispose();

    public void ResetForPool()
    {
        m_surface.Dispose();
        m_inspect = null;
        m_ImgCard.texture = null;
        m_TxtCount.text = string.Empty;
    }

    public void SetGold(long count)
    {
        // 切到金币时也使旧卡图请求失效。
        ResetForPool();
        m_ImgGold.gameObject.SetActive(true);
        ApplyNativeSize(m_ImgGold);
        m_ImgCard.gameObject.SetActive(false);
        m_TxtCount.gameObject.SetActive(true);
        m_TxtCount.text = count.ToString();
    }

    public void SetCard(string cardId, int rarity, long count, Action inspect)
    {
        ResetForPool();
        m_inspect = inspect;
        m_ImgGold.gameObject.SetActive(false);
        m_ImgCard.gameObject.SetActive(true);
        var profile = m_CardVisuals.Profile(CardDisplayContext.Reward);
        m_TxtCount.gameObject.SetActive(profile.Count != CardCountMode.Hidden);
        m_TxtCount.text = profile.Quantity(0, 0, count).ToString();
        m_surface.BindAsync(m_ImgCard, m_CardVisuals, CardDisplayContext.Reward,
            CardAppearanceKey.ForArt(cardId, rarity), ready: ready =>
            {
                m_Inspect.interactable = ready && profile.AllowInspect;
                if (ready) ApplyNativeSize(m_ImgCard);
            }).Forget();
    }

    // 先按贴图像素定尺寸, 超出奖励格时等比缩小以免撑破行高.
    static void ApplyNativeSize(Graphic graphic)
    {
        if (graphic is Image image)
        {
            image.SetNativeSize();
        }
        else if (graphic is RawImage raw)
        {
            raw.SetNativeSize();
        }

        RectTransform rt = graphic.rectTransform;
        RectTransform parent = rt.parent as RectTransform;
        if (parent == null)
        {
            return;
        }

        Vector2 size = rt.sizeDelta;
        if (size.x <= 0f || size.y <= 0f)
        {
            return;
        }

        float maxW = parent.rect.width;
        float maxH = parent.rect.height;
        if (maxW <= 0f || maxH <= 0f)
        {
            return;
        }

        float scale = Mathf.Min(1f, maxW / size.x, maxH / size.y);
        if (scale < 1f)
        {
            rt.sizeDelta = size * scale;
        }
    }
}
