using System;
using System.Collections.Generic;
using System.Linq;
using AChen.Activities;
using Cysharp.Threading.Tasks;
using AChen.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class ActivityRewardItem : MonoBehaviour, IUIPoolItem
{
    [SerializeField] LocalizedText m_Label;
    [SerializeField] LocalizedText m_Amount;
    [SerializeField] LocalizedText m_Cost;
    [SerializeField] LocalizedText m_Action;
    [SerializeField] Button m_Button;
    [SerializeField] Image m_Icon;
    [SerializeField] Sprite m_GoldIcon;
    [SerializeField] Sprite m_CardIcon;
    [SerializeField] CardVisualCatalog m_CardVisuals;
    [SerializeField] RawImage m_Card;
    [SerializeField] Button m_Inspect;
    readonly CardSurfaceBinding m_surface = new();
    Action m_inspect;
    [SerializeField] GameObject m_Claimed;
    [SerializeField] TMP_Text m_Description;
    Action m_click;
    ActivitySnapshot m_state;
    ActivityEntryDefinition m_entry;
    ActivityEntryState m_progress;
    void Awake()
    {
        m_Button.onClick.AddListener(() => m_click());
        m_Inspect.onClick.AddListener(() => m_inspect());
    }
    void OnDestroy() => m_surface.Dispose();
    public void ResetForPool()
    {
        m_surface.Dispose();
        m_Card.texture = null;
        m_inspect = null;
        m_click = null;
        m_state = null;
        m_entry = null;
        m_progress = null;
        m_Description.text = string.Empty;
    }
    public void Bind(ActivitySnapshot state, ActivityEntryDefinition entry, ActivityEntryState progress, ActivityManager manager, Action action, Action<IReadOnlyList<CardDetailEntry>> inspect)
    {
        m_click = action;
        m_state = state; m_entry = entry; m_progress = progress;
        if (state.Definition.Type == ActivityType.SignIn) m_Label.SetKey("ui.activities.sign_in.day", new Dictionary<string, object> { ["day"] = entry.DayIndex });
        else if (state.Definition.Type == ActivityType.Milestone) m_Label.SetKey("ui.activities.milestone", new Dictionary<string, object> { ["count"] = entry.Threshold });
        else m_Label.SetKey(entry.NameKey);
        var descriptions = new List<string>();
        var cardRewards = entry.Rewards.Where(reward => reward.RewardType == ActivityRewardType.Card).ToArray();
        bool summarizeCards = cardRewards.Length >= 10 && cardRewards.All(reward => reward.CardVariant == 0 && reward.Amount == cardRewards[0].Amount);
        if (summarizeCards)
            descriptions.Add(LocalizationService.GetText("ui.activities.reward_all_cards", new Dictionary<string, object>
            { ["count"] = cardRewards.Length, ["copies"] = cardRewards[0].Amount }));
        foreach (var reward in entry.Rewards)
        {
            if (summarizeCards && reward.RewardType == ActivityRewardType.Card) continue;
            descriptions.Add(LocalizationService.GetText(reward.RewardType == ActivityRewardType.Gold ? "ui.activities.reward_gold" : "ui.activities.reward_card",
                new Dictionary<string, object> { ["amount"] = reward.Amount, ["id"] = reward.RewardId, ["variant"] = reward.CardVariant }));
        }
        m_Amount.SetKey("ui.activities.reward_summary", new Dictionary<string, object> { ["rewards"] = string.Join("\n", descriptions) });
        m_Icon.sprite = entry.Rewards[0].RewardType == ActivityRewardType.Gold ? m_GoldIcon : m_CardIcon;
        // 单张卡奖励直接预览发放版本，整包奖励保留原礼包图标和摘要。
        bool singleCard = cardRewards.Length == 1 && entry.Rewards.Count == 1;
        m_Icon.gameObject.SetActive(!singleCard);
        m_Card.gameObject.SetActive(singleCard);
        m_surface.Dispose();
        m_Card.texture = null;
        if (singleCard)
        {
            var card = cardRewards[0];
            var key = CardAppearanceKey.ForArt(card.RewardId, card.CardVariant);
            m_inspect = () => inspect(new[] { new CardDetailEntry(key) });
            m_surface.BindAsync(m_Card, m_CardVisuals, CardDisplayContext.Reward, key,
                ready: ready => m_Inspect.interactable = ready && m_CardVisuals.Profile(CardDisplayContext.Reward).AllowInspect).Forget();
        }
        m_Description.text = entry.Description;
        m_Cost.gameObject.SetActive(entry.CostGold > 0);
        m_Cost.SetKey("ui.activities.cost", new Dictionary<string, object> { ["amount"] = entry.CostGold });
        UpdateAvailability(manager);
    }
    public void UpdateAvailability(ActivityManager manager)
    {
        var entry = m_entry; var progress = m_progress;
        bool canClaim = manager.CanClaim(m_state, entry.Id);
        m_Button.interactable = canClaim;
        m_Claimed.SetActive(progress.Status == "claimed");
        m_Action.SetKey(manager.HasPendingRequest(m_state.Definition.Id, entry.Id) ? "ui.activities.retry" : progress.Status == "claimed" ? (entry.PeriodKind == ActivityPeriodKind.Daily ? "ui.activities.claimed_today" : "ui.activities.claimed") :
            canClaim ? (entry.CostGold > 0 ? "ui.activities.exchange" : "ui.activities.claim") : "ui.activities.locked");
    }
}
