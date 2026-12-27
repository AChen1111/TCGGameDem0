using System;
using System.Linq;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;

namespace AChen.Duel.Presentation
{
    public sealed class BattleCardRowData
    {
        public CardView Card { get; }
        public BattleSceneController Scene { get; }
        public BattleCardRowData(CardView card, BattleSceneController scene)
        { Card = card; Scene = scene; }
    }
    public sealed class BattleCardRow : MonoBehaviour, IRowItem<BattleCardRowData>
    {
        [SerializeField] RectTransform m_root;
        [SerializeField] UnityEngine.UI.Button m_button;
        [SerializeField] UnityEngine.UI.RawImage m_art;
        [SerializeField] CardVisualCatalog m_CardVisuals;
        readonly CardSurfaceBinding m_surface = new();
        [SerializeField] UnityEngine.UI.Image m_background;
        [SerializeField] TextMeshProUGUI m_name;
        [SerializeField] TextMeshProUGUI m_info;
        Action<int> m_selected = delegate { };
        BattleCardRowData m_data;
        int m_index;
        public int RowCardCount => 1;
        void Awake() => m_button.onClick.AddListener(Select);
        void Select()
        {
            if (!m_data.Scene.Source.Current.CanBrowseCards) return;
            m_selected(m_index);
            Vector2 anchor = RectTransformUtility.WorldToScreenPoint(m_data.Scene.BattleUICamera, m_root.TransformPoint(m_root.rect.center));
            m_data.Scene.ShowCardActions(m_data.Card.InstanceId, anchor);
        }
        public void ResetForPool()
        {
            m_surface.Dispose();
            m_data = null;
            m_selected = null;
            m_art.texture = null;
            m_name.text = m_info.text = string.Empty;
        }
        void OnDestroy() => m_surface.Dispose();
        public void SetRowData(int rowIndex, List<BattleCardRowData> allData, int selectedIndex, Action<int> onSelected)
        {
            m_index = rowIndex; m_selected = onSelected; m_data = allData[rowIndex];
            var card = m_data.Card;
            m_surface.BindAsync(m_art, m_CardVisuals, CardDisplayContext.Battle,
                new CardAppearanceKey(card.Definition.CardId, card.ArtId, card.Rarity)).Forget();
            m_name.text = LocalizationService.GetText("card." + m_data.Card.Definition.CardId + ".name");
            m_info.text = m_data.Card.Zone.Kind==DuelZone.ExtraDeck
                ? m_data.Card.Actions.Any(a=>a.Kind==DuelActionKind.SpecialSummon)?"可特殊召唤":"当前没有可用的召唤动作"
                : m_data.Card.Actions.Any(a=>a.Kind==DuelActionKind.Activate)?"可发动效果":BattleLabels.Position(m_data.Card.Position);
            m_button.interactable = m_data.Scene.Source.Current.CanBrowseCards;
            m_background.color = rowIndex == selectedIndex ? new Color(.19f, .3f, .38f, 1) : new Color(.035f, .065f, .08f, .98f);
        }
    }
}
