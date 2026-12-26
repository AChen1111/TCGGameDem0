using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System;
using AChen.Decks;
using AChen.Player;
using Cysharp.Threading.Tasks;

public class DeckListWindow : AWindowController
{
    // --tag_start: 自动生成--
    [SerializeField] Button m_BtnBack;
    [SerializeField] TextMeshProUGUI m_TxtTotal;
    [SerializeField] Button m_BtnNew;
    [SerializeField] GameObject m_GoEmpty;
    // --tag_end: 自动生成--

    [SerializeField] RectTransform m_Content;
    [SerializeField] DeckListItem m_ItemPrefab;
    [SerializeField] CanvasGroup m_Controls;
    readonly UIPooledList<DeckListItem> m_rows = new();
    bool m_busy;
    protected override void AddListeners()
    { m_BtnBack.onClick.AddListener(UI_Close); m_BtnNew.onClick.AddListener(Create); }
    protected override void RemoveListeners()
    { m_BtnBack.onClick.RemoveListener(UI_Close); m_BtnNew.onClick.RemoveListener(Create); }
    protected override void OnOpen() => Reload().Forget();
    protected override void OnResume() => Reload().Forget();
    protected override void OnClose()
    {
        m_rows.Clear();
        SetBusy(false);
    }
    async UniTask Reload()
    {
        if (m_busy) return;
        var lifetime = ScreenToken;
        SetBusy(true);
        await RunGuardedAsync(async ct =>
        {
            var decks = await PlayerSession.Instance.GetDecksAsync(ct);
            ct.ThrowIfCancellationRequested();
            m_rows.Resize(m_UIFrame.Pools, m_ItemPrefab, m_Content, decks.Count);
            for (int i = 0; i < decks.Count; i++) m_rows[i].Bind(decks[i], this);
            m_TxtTotal.text = decks.Count.ToString();
            m_GoEmpty.SetActive(decks.Count == 0);
        }, "读取卡组", "err.deck.load");
        if (!lifetime.IsCancellationRequested) SetBusy(false);
    }
    void SetBusy(bool busy) { m_busy = busy; m_Controls.interactable = !busy; }
    public void Edit(Guid id) => RequestOpenWindow(AddressKeys.Prefab.DeckEditWindow, new DeckEditWindowProperties(id));
    void Create()
    {
        Guid created = Guid.Empty;
        RequestOpenWindow(AddressKeys.Prefab.DeckNameWindow, new DeckNameWindowProperties(string.Empty, false,
            async (name, ct) => { created = (await PlayerSession.Instance.CreateDeckAsync(name, ct)).Id; }, () => Edit(created)));
    }
    public void Delete(DeckData deck) => Confirm("ui.deck.delete_confirm", () => DeleteAsync(deck).Forget(),
        new System.Collections.Generic.Dictionary<string, object> { ["name"] = deck.Name });
    async UniTask DeleteAsync(DeckData deck)
    {
        var lifetime = ScreenToken;
        SetBusy(true);
        await RunGuardedAsync(ct => PlayerSession.Instance.DeleteDeckAsync(deck.Id, deck.Revision, ct), "删除卡组", "err.deck.delete");
        if (lifetime.IsCancellationRequested) return;
        SetBusy(false);
        await Reload();
    }
}
