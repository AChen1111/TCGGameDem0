using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class DeckCardCell : MonoBehaviour, IUIPoolItem, IPointerDownHandler, IBeginDragHandler, IDragHandler, IEndDragHandler, IDropHandler
{
    [SerializeField] DeckCardView m_View;
    [SerializeField] TMP_Text m_Quantity;
    [SerializeField] TMP_Text m_Rarity;
    [SerializeField] Image m_Dim;
    [SerializeField] GameObject m_Selected;
    [SerializeField] Button m_Button;
    [SerializeField] Image m_LimitIcon;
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
    public void OnDrop(PointerEventData e) => m_data.Window.DropOnCard(m_data);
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
        m_View.SetContext(data.InDeck ? CardDisplayContext.DeckEntry : CardDisplayContext.DeckCandidate);
        var profile = m_View.Profile;
        m_Quantity.gameObject.SetActive(profile.Count != CardCountMode.Hidden);
        m_Quantity.text = profile.Quantity(data.Owned, AChen.Player.PlayerSession.Instance.Inventory.Get(data.CardId).Total).ToString();
        m_Rarity.gameObject.SetActive(profile.ShowVersion || profile.ShowName);
        if (profile.ShowName || profile.ShowVersion)
            m_Rarity.text = profile.ShowName ? LocalizationService.GetText("card." + data.CardId + ".name")
                : LocalizationService.GetText("ui.rarity." + data.Rarity);
        CardOverlayView.BindState(m_Dim, m_Selected, profile, data.Owned, selected);
        CardOverlayView.BindLimit(m_LimitIcon, m_View.Visuals, profile, data.CardId);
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
