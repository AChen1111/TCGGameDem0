using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using AChen.Duel.Presentation;
using UnityEngine.UI;

public sealed class BattleSelectionProperties : IPanelProperties
{
    public BattleSceneController Scene { get; }
    public ZoneRef? BrowseZone { get; }
    public IReadOnlyList<ZonePreviewCard> Cards { get; }
    public BattleSelectionProperties(BattleSceneController scene) { Scene = scene; }
    public BattleSelectionProperties(BattleSceneController scene, ZoneRef zone, IReadOnlyList<ZonePreviewCard> cards)
    { Scene = scene; BrowseZone = zone; Cards = cards; }
}
public sealed class BattleSelectionPanel : APanelController<BattleSelectionProperties>
{
    // --tag_start: 自动生成--
    [SerializeField] TextMeshProUGUI m_TxtTitle;
    [SerializeField] TextMeshProUGUI m_TxtCount;
    [SerializeField] TextMeshProUGUI m_TxtPage;
    [SerializeField] Button m_BtnPrevious;
    [SerializeField] TextMeshProUGUI m_TxtPrevious;
    [SerializeField] Button m_BtnNext;
    [SerializeField] TextMeshProUGUI m_TxtNext;
    [SerializeField] Button m_BtnCancel;
    [SerializeField] TextMeshProUGUI m_TxtCancel;
    [SerializeField] Button m_BtnConfirm;
    [SerializeField] TextMeshProUGUI m_TxtConfirm;
    [SerializeField] Button m_BtnReset;
    [SerializeField] TextMeshProUGUI m_TxtReset;
    // --tag_end: 自动生成--
    [SerializeField] TextMeshProUGUI m_title, m_count, m_page, m_confirmLabel;
    [SerializeField] UnityEngine.UI.Button m_confirm, m_cancel, m_previous, m_next, m_reset;
    [SerializeField] TMP_InputField m_search;
    [SerializeField] BattleSelectionItem m_itemPrefab;
    [SerializeField] RectTransform m_content;
    [SerializeField] UnityEngine.UI.ScrollRect m_scroll;
    readonly List<string> m_selected = new List<string>();
    readonly UIPooledList<BattleSelectionItem> m_items = new();
    const int NamesPerPage = 5;
    const int ServerPageSize = 100;
    int m_firstName;
    float m_queryAt = -1;
    DuelSelectionView m_choice = DuelSelectionView.Empty;
    DuelSelectionOption[] m_filtered = Array.Empty<DuelSelectionOption>();
    bool Browsing => Properties.BrowseZone.HasValue;
    protected override float TransitionDuration => 0;
    protected override void OnResume() { Unbind(); OnOpen(); }
    protected override void OnOpen()
    {
        m_confirm.onClick.AddListener(Confirm); m_cancel.onClick.AddListener(Cancel);
        m_previous.gameObject.SetActive(false); m_next.gameObject.SetActive(false);
        m_page.gameObject.SetActive(false); m_reset.gameObject.SetActive(false); m_count.gameObject.SetActive(false);
        m_confirm.gameObject.SetActive(!Browsing);
        m_cancel.gameObject.SetActive(true);
        m_TxtCancel.text = Browsing ? "关闭" : "取消";
        m_previous.onClick.AddListener(PreviousPage);
        m_next.onClick.AddListener(NextPage);
        m_search.characterLimit = 128;
        ((TMP_Text)m_search.placeholder).text = LocalizationService.GetText("ui.workshop.search");
        m_search.onValueChanged.AddListener(SearchChanged);
        Properties.Scene.Source.Changed += Changed;
        if (Browsing)
        {
            var zone = Properties.BrowseZone.Value;
            m_title.text = (zone.Player == 0 ? "我方 · " : "对方 · ") + BattleLabels.Zone(zone.Kind) + " · " + Properties.Cards.Sum(c => c.Count);
            m_cancel.interactable = true; m_search.gameObject.SetActive(false);
            ((RectTransform)m_scroll.transform).anchoredPosition = new Vector2(0, -50);
            m_filtered = Properties.Cards.SelectMany(c => Enumerable.Range(0, c.Count).Select(i =>
                new DuelSelectionOption(c.CardId + ":" + i, c.Known ? "" : "隐藏卡牌",
                    c.Known ? c.DefinitionId : "", c.CardId, c.ArtId, c.Rarity))).ToArray();
            Draw();
        }
        else Refresh();
    }
    void Changed(DuelViewChange change)
    {
        if (Browsing) return;
        if (change.Kind != DuelChangeKind.Timer && Properties.Scene.Source.Current.Choice.Active) Refresh();
        if (change.Kind == DuelChangeKind.Rejected) m_title.text = m_choice.Prompt + "\n" + change.Message;
    }
    void Refresh()
    {
        var choice = Properties.Scene.Source.Current.Choice;
        if (choice.Id == m_choice.Id) return;
        bool continuing = m_choice.RemoteNames && choice.RemoteNames;
        m_choice = choice; m_selected.Clear();
        m_title.text = choice.Prompt; m_cancel.interactable = choice.CanCancel;
        m_search.gameObject.SetActive(choice.Searchable);
        m_previous.gameObject.SetActive(choice.Searchable);
        m_next.gameObject.SetActive(choice.Searchable);
        m_page.gameObject.SetActive(choice.Searchable);
        if (!continuing)
        {
            m_queryAt = -1;
            m_firstName = 0;
            m_search.SetTextWithoutNotify("");
        }
        ((RectTransform)m_scroll.transform).anchoredPosition = new Vector2(0, choice.Searchable ? -80 : -50);
        Filter(m_search.text.Trim());
    }
    void SearchChanged(string text)
    {
        m_firstName = 0;
        m_selected.Clear();
        if (!m_choice.RemoteNames) { Filter(text.Trim()); return; }
        m_queryAt = Time.unscaledTime + .15f;
        WaitForNames();
    }
    void Update()
    {
        if (m_queryAt < 0 || Time.unscaledTime < m_queryAt) return;
        m_queryAt = -1;
        Properties.Scene.Source.Submit(new QueryDuelNames(m_search.text.Trim(), 0));
    }
    void WaitForNames()
    {
        m_items.Clear();
        m_page.text = "查询中";
        m_next.interactable = m_previous.interactable = m_confirm.interactable = false;
    }
    void PreviousPage() => TurnPage(-NamesPerPage);
    void NextPage() => TurnPage(NamesPerPage);
    void TurnPage(int change)
    {
        m_selected.Clear();
        m_firstName += change;
        int offset = m_firstName / ServerPageSize * ServerPageSize;
        if (m_choice.RemoteNames && offset != m_choice.NameOffset)
        {
            WaitForNames();
            Properties.Scene.Source.Submit(new QueryDuelNames(m_search.text.Trim(), offset));
            return;
        }
        Filter(m_search.text.Trim());
    }
    void Filter(string query)
    {
        if (!m_choice.Searchable)
        {
            m_filtered = m_choice.Options.ToArray();
            Draw();
            return;
        }
        if (m_choice.RemoteNames && (m_choice.NameQuery != query || m_queryAt >= 0)) return;
        var matches = m_choice.RemoteNames ? m_choice.Options : m_choice.Options
            .Where(o => o.SearchText.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        int total = m_choice.RemoteNames ? m_choice.NameTotal : matches.Count;
        m_filtered = matches.Skip(m_firstName - m_choice.NameOffset).Take(NamesPerPage).ToArray();
        m_previous.interactable = m_firstName > 0;
        m_next.interactable = m_firstName + NamesPerPage < total;
        m_page.text = total == 0 ? "无结果" : $"{1 + m_firstName / NamesPerPage} / {(total + NamesPerPage - 1) / NamesPerPage}";
        Draw();
    }
    void Draw()
    {
        m_items.Resize(m_UIFrame.Pools, m_itemPrefab, m_content, m_filtered.Length);
        for (int i = 0; i < m_filtered.Length; i++)
        {
            var option = m_filtered[i];
            var item = m_items[i];
            item.Bind(option, Select);
            item.SetSelected(m_selected.IndexOf(option.Key) + 1);
        }
        UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(m_content);
        m_scroll.horizontalNormalizedPosition = 0;
        if (!Browsing) Count();
    }
    void Select(DuelSelectionOption option, BattleSelectionItem item)
    {
        if (Browsing)
        {
            if (option.DefinitionId.Length == 0) return;
            Properties.Scene.InspectChoice(option);
            if (option.CardId != 0 && Properties.Scene.Source.Mode != DuelSessionMode.Replay)
                Properties.Scene.ShowCardActions(option.CardId, item.ScreenAnchor(Properties.Scene.BattleUICamera));
            return;
        }
        if (m_selected.Contains(option.Key)) m_selected.Remove(option.Key);
        else
        {
            if (m_choice.Max == 1) m_selected.Clear();
            if (m_selected.Count >= m_choice.Max) return;
            m_selected.Add(option.Key);
        }
        if (m_choice.PreviewAttack) Properties.Scene.Source.Submit(new PreviewDuelTarget(m_selected.Count == 0 ? -1 : option.CardId));
        if (option.DefinitionId.Length > 0) Properties.Scene.InspectChoice(option);
        for (int i = 0; i < m_items.Count; i++) m_items[i].SetSelected(m_selected.IndexOf(m_filtered[i].Key) + 1);
        Count();
    }
    void Count()
    {
        m_confirm.interactable = m_selected.Count >= m_choice.Min && m_selected.Count <= m_choice.Max;
        m_confirmLabel.color = m_confirm.interactable ? new Color(.8f, 1, 0) : new Color(.35f, .43f, .06f);
        m_title.text = m_choice.Prompt + " " + m_selected.Count + "/" + m_choice.Max + (m_choice.Ordered ? "（按点击顺序）" : "");
    }
    void Confirm() => Properties.Scene.Source.Submit(new ConfirmDuelSelection(m_choice.Id, m_selected));
    void Cancel() { if (Browsing) Properties.Scene.CloseZone(); else Properties.Scene.CancelAction(); }
    protected override void OnHide() => Unbind();
    protected override void OnClose() => Unbind();
    void Unbind()
    {
        Properties.Scene.Source.Changed -= Changed;
        m_previous.onClick.RemoveListener(PreviousPage);
        m_next.onClick.RemoveListener(NextPage);
        m_queryAt = -1;
        m_confirm.onClick.RemoveAllListeners(); m_cancel.onClick.RemoveAllListeners(); m_search.onValueChanged.RemoveAllListeners();
        m_items.Clear();
        m_selected.Clear();
        m_filtered = Array.Empty<DuelSelectionOption>();
        m_choice = DuelSelectionView.Empty;
    }
}
