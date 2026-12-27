using System;
using System.Collections.Generic;
using System.Linq;
using AChen.Duel.ClientTesting;
using AChen.Duel.Core;
using UnityEditor;
using UnityEngine.UIElements;

namespace AChen.Duel.Editor
{
    public sealed partial class DuelDebugWindow
    {
        DuelEngine m_observed, m_preview;
        long m_revision = -1;
        long m_historyRevision = -1;
        int m_inspected;

        void Poll()
        {
            bool live = Live;
            var run = Field<Button>("run");
            run.SetEnabled(!m_loading && (live || !EditorApplication.isPlayingOrWillChangePlaymode));
            run.text = live ? "按草稿重新开局" : "启动离线对局";
            Field<Button>("capture").SetEnabled(live && !m_loading);
            var current = live ? DuelDebugScenario.LiveEngine : default;
            long revision = live ? current.State.Revision : -1;
            Field<Label>("live").text = live ? Describe(current.State)
                : EditorApplication.isPlayingOrWillChangePlaymode ? "当前未接入离线调试局" : "离线草稿";
            bool changed = m_observed != current || revision != m_revision;
            if (!changed && m_historyRevision == DuelDebugScenario.HistoryRevision) return;
            m_observed = current;
            m_revision = revision;
            m_historyRevision = DuelDebugScenario.HistoryRevision;
            if (changed && m_tab == 1) RefreshMonitor(true);
            if (m_tab == 2) RefreshHistory();
        }

        static string Describe(DuelState state) =>
            $"T{state.Turn}  P{state.TurnPlayer + 1}  {Phases[(int)state.Phase]}  ·  LP {state.Players[0].LifePoints} / {state.Players[1].LifePoints}";

        static void RuleText(VisualElement parent, CardDefinition card)
        {
            if (card.RulesText.Length > 0) AddLabel(parent, card.RulesText);
            foreach (var ability in card.Abilities) AddLabel(parent, ability.Text);
        }

        void RefreshMonitor(bool rebuild = false)
        {
            var cards = Element("cards");
            var pane = Element("diagnosis");
            cards.Clear();
            pane.Clear();
            Field<Label>("cardsTitle").text = Live ? "当前离线对局" : "编辑草稿预览";
            if (!Live)
            {
                string error = m_draft.Validate();
                if (error.Length > 0) { AddLabel(pane, error, "warn"); return; }
                if (rebuild) m_preview = m_draft.CreateEngine();
            }
            var engine = Live ? DuelDebugScenario.LiveEngine : m_preview;
            string query = Field<TextField>("filter").value.Trim();
            var matches = engine.State.Cards.Where(card =>
                CardCaption(card).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || card.DefinitionId.Contains(query)).ToArray();
            if (matches.Length == 0) { AddLabel(pane, "没有匹配的场上或区域卡片。"); return; }
            if (!matches.Any(c => c.InstanceId == m_inspected)) m_inspected = matches[0].InstanceId;
            foreach (var card in matches)
            {
                var item = AddButton(cards, CardCaption(card), () => { m_inspected = card.InstanceId; RefreshMonitor(); });
                item.AddToClassList("item");
                item.EnableInClassList("active", card.InstanceId == m_inspected);
            }
            Inspect(pane, engine, matches.Single(c => c.InstanceId == m_inspected));
        }

        static string CardCaption(DuelCardState card) =>
            $"P{card.Controller + 1}　{Location(card.Zone, card.Slot)}　#{card.InstanceId}  {Catalog.Get(card.DefinitionId).Name}";

        static void Inspect(VisualElement pane, DuelEngine engine, DuelCardState card)
        {
            var state = engine.State;
            var printed = Catalog.Get(card.DefinitionId);
            AddLabel(pane, CardCaption(card), "heading");
            AddLabel(pane, $"{Describe(state)}　{state.Window}　{(state.Finished ? "已结束" : $"P{state.WaitingSeat + 1} 行动")}");
            AddLabel(pane, $"{printed.CardId}　{Positions[(int)card.Position]}　素材 {card.Materials.Count}　盖放回合 {card.SetTurn}　出场回合 {card.SummonedTurn}");
            if (printed.Kind == RuleCardKind.Monster)
                AddLabel(pane, $"攻击 {card.CurrentAtk}　守备 {card.CurrentDef}　等级 {card.CurrentLevel}　{printed.MaterialText}");
            if (card.Negated) AddLabel(pane, "效果当前被无效。能否发动仍取决于发动条件。", "warn");
            var actions = engine.QueryLegalActions(card.Controller).Where(a => a.Card.Equals(card.Ref)).ToArray();
            AddLabel(pane, actions.Length > 0 ? "可用操作　" + string.Join("、", actions.Select(a =>
                a.Label.Length > 0 ? a.Label : ActionTitle(a.Kind)).Distinct()) : "该卡当前没有主动操作", "entry");
            if (card.Zone == DuelZone.ExtraDeck)
            {
                var groups = engine.GetExtraSummonMaterialGroups(card, card.Controller);
                AddLabel(pane, $"符合直接出场条件的素材组合　{groups.Count}");
                foreach (var group in groups.Take(8))
                    AddLabel(pane, string.Join(" + ", group.Select(c => $"#{c.InstanceId} {Catalog.Get(c.DefinitionId).Name}")), "muted");
            }
            foreach (var handler in engine.Abilities.Handlers.Where(h => h.CardId == card.DefinitionId))
            {
                string reason = DuelDebugScenario.Explain(engine, card, handler);
                AddLabel(pane, $"效果 {handler.AbilityId}　速度 {handler.Speed}　{handler.GetType().Name}", "entry");
                AddLabel(pane, reason.Length == 0 ? "可发动" : "不可发动　" + reason, reason.Length == 0 ? "good" : "warn");
                foreach (var action in actions.Where(a => a.AbilityId == handler.AbilityId))
                {
                    if (action.SelectionCards.Count > 0)
                        AddLabel(pane, $"需选 {action.MinSelections} 至 {action.MaxSelections} 张　候选 {string.Join("、", action.SelectionCards.Select(c => "#" + c.InstanceId))}");
                    if (action.Targets.Count > 0)
                        AddLabel(pane, "可选对象　" + string.Join("、", action.Targets.Select(t => "#" + t.InstanceId)));
                }
            }
            AddLabel(pane, "相关持续效果", "entry");
            var effects = DuelDebugScenario.ActiveEffects(engine).Where(e => e.Source.Equals(card.Ref) || e.Target.Equals(card.Ref) ||
                e.NameId == printed.OriginalNameId || e.Target.InstanceId == 0 && (e.Player < 0 || e.Player == card.Controller)).ToList();
            if (effects.Count == 0) AddLabel(pane, "当前无记录", "muted");
            foreach (var effect in effects)
                AddLabel(pane, $"{effect.Kind}　来源 #{effect.Source.InstanceId}　对象 #{effect.Target.InstanceId}　值 {effect.Value}" +
                    (effect.ExpiresTurn > 0 ? $"　至 T{effect.ExpiresTurn}" : ""));
            AddLabel(pane, "卡片文本", "entry");
            RuleText(pane, printed);
        }

        static string ActionTitle(DuelCommandKind kind) => kind switch
        {
            DuelCommandKind.NormalSummon => "通常召唤", DuelCommandKind.SpecialSummon => "特殊召唤",
            DuelCommandKind.SetMonster or DuelCommandKind.SetSpellTrap => "盖放", DuelCommandKind.Attack => "攻击",
            DuelCommandKind.Activate => "发动", DuelCommandKind.ChangePosition => "变更表示形式", _ => kind.ToString()
        };

        IEnumerable<string> Events()
        {
            bool only = Field<Toggle>("linksOnly").value;
            return DuelDebugScenario.Events(only).Reverse();
        }

        void RefreshHistory()
        {
            var chain = Element("chain");
            var log = Element("events");
            chain.Clear();
            log.Clear();
            AddLabel(chain, "当前连锁", "heading");
            if (!Live) { AddLabel(chain, "从场面编辑页启动离线对局后，操作会自动记录到这里。"); return; }
            var state = DuelDebugScenario.LiveEngine.State;
            AddLabel(chain, $"{state.Window}　{state.BattleStep}");
            if (state.Window == TimingWindow.Decision) AddLabel(chain, state.PendingDecision.Prompt);
            if (state.Chain.Count == 0) AddLabel(chain, "当前没有待处理的连锁。");
            foreach (var link in state.Chain.AsEnumerable().Reverse())
            {
                AddLabel(chain, $"C{link.Number}　P{link.Player + 1}　{Catalog.Get(link.DefinitionId).Name}", "entry");
                AddLabel(chain, $"效果 {link.AbilityId}　速度 {link.Speed}　步骤 {link.Step}");
                if (link.ActivationNegated || link.EffectNegated) AddLabel(chain, link.ActivationNegated ? "发动无效" : "效果无效", "warn");
                if (link.Targets.Count > 0) AddLabel(chain, "对象　" + string.Join("、", link.Targets));
                if (link.Costs.Count > 0) AddLabel(chain, "代价　" + string.Join("、", link.Costs));
            }
            foreach (var entry in Events()) AddLabel(log, entry, "entry");
        }
    }
}
