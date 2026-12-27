using System;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AChen.Duel.Presentation
{
    public sealed class BattleSelectionItem : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IUIPoolItem
    {
        [SerializeField] UnityEngine.UI.Button m_button;
        [SerializeField] UnityEngine.UI.RawImage m_art;
        [SerializeField] CardVisualCatalog m_CardVisuals;
        [SerializeField] Texture m_back;
        [SerializeField] TextMeshProUGUI m_label, m_order;
        [SerializeField] GameObject m_selected;
        Vector2 m_pointerStart;
        bool m_click;
        CardArtwork m_backArtwork;
        readonly CardSurfaceBinding m_surface = new();
        DuelSelectionOption m_option;
        Action<DuelSelectionOption, BattleSelectionItem> m_select;
        void Awake()
        {
            m_backArtwork = CardArtwork.FromTexture(m_back);
            m_button.onClick.AddListener(Click);
        }
        void Click() { if (m_click) m_select(m_option, this); }
        public Vector2 ScreenAnchor(Camera camera) => RectTransformUtility.WorldToScreenPoint(camera, transform.position);
        public void OnPointerDown(PointerEventData eventData) { m_pointerStart = eventData.position; m_click = true; }
        public void OnPointerUp(PointerEventData eventData) { m_click &= Vector2.Distance(m_pointerStart, eventData.position) <= 8; }
        public void Bind(DuelSelectionOption option, Action<DuelSelectionOption, BattleSelectionItem> select)
        {
            m_click = false;
            m_option = option;
            m_select = select;
            if (option.IsDeclaration)
            {
                string id = Core.DuelCardCatalog.CreateDefault().DeclarationCardId(option.Key);
                m_label.gameObject.SetActive(true);
                m_label.rectTransform.anchoredPosition = new Vector2(5, -157);
                m_label.rectTransform.sizeDelta = new Vector2(150, 68);
                m_label.enableAutoSizing = true;
                m_label.fontSizeMin = 14;
                m_label.fontSizeMax = 20;
                m_label.text = LocalizationService.GetText("card." + id + ".name");
                m_art.gameObject.SetActive(true);
                m_art.rectTransform.anchoredPosition = new Vector2(30, -8);
                m_art.rectTransform.sizeDelta = new Vector2(100, 146);
                m_surface.BindAsync(m_art, m_CardVisuals, CardDisplayContext.Battle, CardAppearanceKey.Original(id)).Forget();
                return;
            }
            m_art.rectTransform.anchoredPosition = new Vector2(10, -8);
            m_art.rectTransform.sizeDelta = new Vector2(140, 205);
            m_label.enableAutoSizing = false;
            m_label.fontSize = 20;
            bool card = option.DefinitionId.Length > 0 || option.CardId != 0 || option.Label == "隐藏卡牌";
            m_art.gameObject.SetActive(card);
            if (option.DefinitionId.Length > 0)
                m_surface.BindAsync(m_art, m_CardVisuals, CardDisplayContext.Battle,
                    new CardAppearanceKey(option.DefinitionId, option.ArtId, option.Rarity)).Forget();
            else
            {
                m_surface.Dispose();
                m_art.material = m_CardVisuals.Material(0);
                m_backArtwork.ApplyTo(m_art);
                m_art.enabled = true;
            }
            if (!card) { m_label.rectTransform.anchoredPosition = new Vector2(6, -70); m_label.rectTransform.sizeDelta = new Vector2(148, 150); }
            m_label.text = option.Label; m_label.gameObject.SetActive(!card);
        }
        void OnDestroy() => m_surface.Dispose();
        public void ResetForPool()
        {
            m_surface.Dispose();
            m_click = false;
            m_option = null;
            m_select = null;
            m_art.texture = null;
            m_label.text = "";
            SetSelected(0);
        }
        public void SetSelected(int order)
        { m_selected.SetActive(order > 0); m_order.text = order > 0 ? order.ToString() : ""; }
    }
}
