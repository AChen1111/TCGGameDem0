using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using AChen.Networking;

public sealed class DeckCardCell : MonoBehaviour, IUIPoolItem, IPointerDownHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    [SerializeField] DeckCardView m_View;
    [SerializeField] TMP_Text m_Quantity;
    // Keep the authored field name stable; this label displays the card name.
    [SerializeField] TMP_Text m_Rarity;
    [SerializeField] Image m_Dim;
    [SerializeField] GameObject m_Selected;
    [SerializeField] Button m_Button;
    [SerializeField] Image m_LimitIcon;
    [SerializeField] Sprite[] m_LimitSprites;
    DeckCardData m_data;
    Action<int> m_select;
    int m_index;
    bool m_cardDrag, m_suppressClick;
    public DeckCardView View => m_View;
    public DeckCardData Data => m_data;
    void Awake() => m_Button.onClick.AddListener(Click);
    void Select() => m_select(m_index);
    void Click()
    {
        if (m_suppressClick) return;
        var data = m_data;
        var texture = m_View.Texture;
        var center = m_View.ArtRect.TransformPoint(m_View.ArtRect.rect.center);
        Select();
        if (!data.InDeck && data.Owned > 0) data.Window.AddCardFromClick(data, texture, center);
    }
    public void OnPointerDown(PointerEventData e) => m_suppressClick = false;
    public void ResetForPool()
    {
        m_data = null;
        m_select = null;
        m_index = -1;
        m_cardDrag = m_suppressClick = false;
        m_View.ResetForPool();
    }

    public void Bind(DeckCardData data, int index, bool selected, Action<int> select)
    {
        m_data = data; m_index = index; m_select = select;
        m_Quantity.gameObject.SetActive(!data.InDeck);
        m_Quantity.text = data.Owned.ToString();
        m_Rarity.gameObject.SetActive(false);
        m_Dim.enabled = !data.InDeck && data.Owned == 0;
        m_Selected.SetActive(selected);
        int limit = LocalGameConfiguration.DeckRules.GetMaxCopies(data.CardId);
        m_LimitIcon.gameObject.SetActive(limit < 3);
        if (limit < 3) m_LimitIcon.sprite = m_LimitSprites[limit];
        data.Window.BindCard(m_View, data, SetInputEnabled);
    }
    // Button 负责点击，本组件负责拖拽，两条输入路径使用同一个就绪状态。
    void SetInputEnabled(bool ready) => enabled = m_Button.interactable = ready;

    public void OnBeginDrag(PointerEventData e)
    {
        m_suppressClick = true;
        m_cardDrag = Mathf.Abs(e.delta.x) >= Mathf.Abs(e.delta.y);
        if (m_cardDrag)
        {
            // Selection refreshes the virtual row, so preserve its loaded art first.
            var texture = m_View.Texture;
            Select();
            m_data.Window.BeginCardDrag(m_data, texture, e.position);
        }
        else
        {
            // 行滚出视口后会重新绑定，后续的拖动和抬手交给滚动容器。
            e.pointerDrag = m_data.Window.ScrollFor(m_data).gameObject;
            ExecuteEvents.Execute(e.pointerDrag, e, ExecuteEvents.beginDragHandler);
        }
    }
    public void OnDrag(PointerEventData e)
    {
        if (m_cardDrag) m_data.Window.MoveCardDrag(e.position);
    }
    public void OnEndDrag(PointerEventData e)
    {
        if (m_cardDrag) m_data.Window.EndCardDrag();
        m_cardDrag = false;
    }
}
