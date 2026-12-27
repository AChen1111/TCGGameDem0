using System;
using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    public sealed partial class DuelEngine
    {
        // 在允许开启新诱发连锁的边界集中处理事实，连锁响应、结算和玩家选择期间不插入检查点。
        void ProcessCheckpoints()
        {
            if (State.Finished || State.Window == TimingWindow.Resolving || State.Window == TimingWindow.ChainResponse
                || State.PendingDecision != null || State.ActiveTrigger != null) return;
            if (State.PendingFacts.Count == 0) { ContinueAfterTriggers(); return; }
            AdvanceLingeringEffects(State.PendingFacts.ToArray());
            var facts = State.PendingFacts.ToArray();
            State.PendingFacts.Clear();
            State.LastCheckpointEvents = facts.ToList();
            State.PendingTriggers.RemoveAll(t => !t.Public);
            // “……时，可以”的可选诱发需发生在最后一个有效事件组，选择提示与规则移动不占该位置。
            long lastGroup = facts.Where(f => f.Kind != DuelEventKind.DecisionOpened
                && !(f.Kind == DuelEventKind.Moved && f.Cause == MoveCause.Rule)).Select(f => f.GroupId).LastOrDefault();
            foreach (var card in State.Cards.OrderBy(c => c.InstanceId))
            foreach (var (ability, since) in AbilitiesFor(card))
            {
                if (!(ability is ITriggeredAbility triggerRule)) continue;
                foreach (var fact in facts)
                {
                    // 赋予前已发生的事件不能补发诱发效果。
                    if (fact.Id < since) continue;
                    // 用事件时的快照确认来源及公开性，避免事后场面变化改变当时的诱发身份。
                    var atEvent = fact.PresentCards.FirstOrDefault(c => c.Ref.Equals(card.Ref));
                    if (atEvent == null) continue;
                    var context = new EffectContext(this, card.Controller, card.InstanceId, card.Ref, fact);
                    if (!triggerRule.IsTriggered(context, fact) || !ability.CanActivate(context)) continue;
                    if (triggerRule.OptionalWhen && fact.GroupId != lastGroup) continue;
                    if (State.PendingTriggers.Any(t => t.Source.Equals(card.Ref) && t.AbilityId == ability.AbilityId && t.GroupId == fact.GroupId)) continue;
                    State.PendingTriggers.Add(new PendingTrigger { Source = card.Ref, Player = card.Controller,
                        AbilityId = ability.AbilityId, Mandatory = triggerRule.Mandatory, OptionalWhen = triggerRule.OptionalWhen,
                        EventId = fact.Id, GroupId = fact.GroupId, Public = (atEvent.VisibleToMask & 3) == 3 });
                }
            }
            BuildTriggerChain();
        }

        // 同时诱发按：回合玩家必发、对方必发、回合玩家选发、对方选发的顺序组织。
        int TriggerPriority(PendingTrigger trigger) => (trigger.Mandatory ? 0 : 2) + (trigger.Player == State.TurnPlayer ? 0 : 1);

        bool StillCanTrigger(PendingTrigger trigger)
        {
            var source = State.Cards.FirstOrDefault(c => c.Ref.Equals(trigger.Source));
            if (source == null || !(ActiveAbility(source, trigger.AbilityId) is IAbilityHandler ability)) return false;
            if (BlockedByDeclaredName(source)) return false;
            var fact = State.LastCheckpointEvents.FirstOrDefault(f => f.Id == trigger.EventId);
            if (fact == null || !ability.CanActivate(new EffectContext(this, trigger.Player, source.InstanceId, trigger.Source, fact))) return false;
            return !(ability is IActivationUsageLimit usage && State.UsedAbilities.TryGetValue(UsageKey(trigger.Player, usage, trigger.Source), out int used) && used >= usage.Limit);
        }

        void BuildTriggerChain()
        {
            // 收集事实之后仍可能发生场面变化，入连锁前重新排除已不满足条件或用尽次数的效果。
            State.PendingTriggers.RemoveAll(t => !StillCanTrigger(t));
            while (State.PendingTriggers.Any(t => t.Public))
            {
                int priority = State.PendingTriggers.Where(t => t.Public).Min(TriggerPriority);
                var group = State.PendingTriggers.Where(t => t.Public && TriggerPriority(t) == priority).ToArray();
                var first = group[0];
                // 单个必发直接处理；选发询问是否发动，同优先级多个效果由玩家决定入链顺序。
                if (group.Length == 1 && first.Mandatory) { BeginTrigger(first); if (State.PendingDecision != null) return; continue; }
                if (group.Length == 1)
                {
                    State.ActiveTrigger = first;
                    SetTriggerDecision(first, "trigger.offer", DecisionKind.YesNo, new[] {
                        new DecisionOption { Id = "yes", Value = "yes", Label = "发动" },
                        new DecisionOption { Id = "no", Value = "no", Label = "不发动" } });
                }
                else
                {
                    var options = group.Select(t => new DecisionOption { Id = TriggerKey(t), Value = TriggerKey(t),
                        Label = TriggerDescription(t) }).ToList();
                    if (!first.Mandatory) options.Add(new DecisionOption { Id = "skip", Value = "skip", Label = "不发动这些效果" });
                    SetTriggerDecision(first, "trigger.order", DecisionKind.ChooseMode, options);
                }
                return;
            }
            State.ActiveTrigger = null;
            // 公开诱发的发动与顺序处理完后，才交出普通响应权，避免提前插入快速效果。
            if (State.Chain.Count > 0)
            {
                State.Window = TimingWindow.ChainResponse;
                State.WaitingSeat = 1 - State.Chain[State.Chain.Count - 1].Player;
                State.ConsecutivePasses = 0;
            }
            else
            {
                if (State.Window == TimingWindow.Decision) OpenResponse();
                ContinueAfterTriggers();
            }
        }

        static string TriggerKey(PendingTrigger trigger) => trigger.Source + ":" + trigger.AbilityId + ":" + trigger.EventId;

        string TriggerDescription(PendingTrigger trigger)
        {
            var definition = m_catalog.Get(Card(trigger.Source.InstanceId).DefinitionId);
            string program = OriginalProgram(trigger.AbilityId);
            var textOwner = program == trigger.AbilityId ? definition : m_catalog.Get(ProgramOwner(program));
            return "「" + definition.Name + "」\n" + textOwner.Abilities.Single(a => a.Id == program).Text;
        }

        void SetTriggerDecision(PendingTrigger trigger, string continuation, DecisionKind kind, IEnumerable<DecisionOption> options, int min = 1, int max = 1)
        {
            State.PendingDecision = new DuelDecision { Id = State.NextDecisionId++, Player = trigger.Player, Kind = kind,
                Prompt = continuation == "trigger.order" ? "请选择本方诱发效果的发动顺序"
                    : TriggerDescription(trigger) + "\n" + (continuation == "trigger.offer" ? "是否发动该诱发效果？"
                        : continuation == "trigger.mode" ? "请选择效果模式"
                        : continuation == "trigger.cost" ? "请选择发动代价" : "请选择效果目标"),
                Min = min, Max = max, SourceId = trigger.Source.InstanceId,
                Continuation = continuation, Options = options.ToList() };
            State.Window = TimingWindow.Decision; State.WaitingSeat = trigger.Player;
            Emit(DuelEventKind.DecisionOpened, trigger.Player, mask: 1 << trigger.Player);
        }

        void BeginTrigger(PendingTrigger trigger)
        {
            State.ActiveTrigger = trigger;
            State.TriggerTargetId = 0; State.TriggerCostIds.Clear(); State.TriggerModeId = "";
            var ability = TriggerAbility(trigger);
            if (ability is IActivationModeSelection modes)
            {
                SetTriggerDecision(trigger, "trigger.mode", DecisionKind.ChooseMode,
                    modes.Modes(new EffectContext(this, trigger.Player, trigger.Source.InstanceId)).Select(m =>
                        new DecisionOption { Id = m.Id, Value = m.Id, Label = m.Label }));
                return;
            }
            PrepareTriggerCosts(trigger);
        }

        void PrepareTriggerCosts(PendingTrigger trigger)
        {
            var ability = TriggerAbility(trigger);
            var context = new EffectContext(this, trigger.Player, trigger.Source.InstanceId, trigger.Source);
            if (ability is IActivationCostSelection cost && cost.MinCosts > 0)
            {
                SetTriggerDecision(trigger, "trigger.cost", DecisionKind.ChooseCards,
                    cost.CostCandidates(context).Select(c => new DecisionOption { Id = c.InstanceId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        Card = c.Ref, HasCard = true, Label = m_catalog.Get(c.DefinitionId).Name }), cost.MinCosts, cost.MaxCosts);
                return;
            }
            PrepareTriggerTarget(trigger);
        }

        void PrepareTriggerTarget(PendingTrigger trigger)
        {
            var ability = TriggerAbility(trigger);
            var context = new EffectContext(this, trigger.Player, trigger.Source.InstanceId, trigger.Source);
            if (ability is IActivationModeSelection modes)
            {
                var mode = modes.Modes(context).Single(m => m.Id == State.TriggerModeId);
                if (mode.HasTarget)
                {
                    SetTriggerDecision(trigger, "trigger.target", DecisionKind.ChooseCards, mode.Targets.Select(reference =>
                        new DecisionOption { Id = reference.InstanceId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            Card = reference, HasCard = true, Label = m_catalog.Get(Card(reference.InstanceId).DefinitionId).Name }));
                    return;
                }
                CommitTrigger(trigger); return;
            }
            if (ability is IActivationTargetSelection targeting && (!(ability is IActivationTargetRequirement requirement) || requirement.RequiresTarget))
            {
                var targets = targeting.TargetCandidates(context).ToArray();
                if (targets.Length == 0) { State.PendingTriggers.Remove(trigger); State.ActiveTrigger = null; return; }
                SetTriggerDecision(trigger, "trigger.target", DecisionKind.ChooseCards,
                    targets.Select(c => new DecisionOption { Id = c.InstanceId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        Card = c.Ref, HasCard = true, Label = m_catalog.Get(c.DefinitionId).Name }));
                return;
            }
            CommitTrigger(trigger);
        }

        void CommitTrigger(PendingTrigger trigger)
        {
            var command = new DuelCommand { Kind = DuelCommandKind.Activate, Player = trigger.Player,
                CardId = trigger.Source.InstanceId, AbilityId = trigger.AbilityId,
                TargetId = State.TriggerTargetId, Cards = State.TriggerCostIds.ToArray() };
            if (State.TriggerModeId.Length != 0) command.Options = new[] { State.TriggerModeId };
            var ability = TriggerAbility(trigger);
            var context = new EffectContext(this, trigger.Player, trigger.Source.InstanceId, trigger.Source);
            if (ability.ValidateActivation(context, command).Length == 0) Activate(command);
            else State.PendingTriggers.Remove(trigger);
            State.ActiveTrigger = null; State.TriggerCostIds.Clear(); State.TriggerTargetId = 0;
        }

        void AnswerTrigger(DuelCommand command)
        {
            var decision = State.PendingDecision;
            var options = command.Options.Select(id => decision.Options.First(o => o.Id == id)).ToArray();
            State.PendingDecision = null;
            if (decision.Continuation == "trigger.order")
            {
                if (options[0].Value == "skip")
                {
                    int priority = State.PendingTriggers.Where(t => t.Public).Min(TriggerPriority);
                    State.PendingTriggers.RemoveAll(t => t.Public && TriggerPriority(t) == priority);
                }
                else BeginTrigger(State.PendingTriggers.First(t => TriggerKey(t) == options[0].Value));
            }
            else if (decision.Continuation == "trigger.offer")
            {
                var trigger = State.ActiveTrigger;
                if (options[0].Value == "yes") BeginTrigger(trigger);
                else { State.PendingTriggers.Remove(trigger); State.ActiveTrigger = null; }
            }
            else if (decision.Continuation == "trigger.cost")
            { State.TriggerCostIds = options.Select(o => o.Card.InstanceId).ToList(); PrepareTriggerTarget(State.ActiveTrigger); }
            else if (decision.Continuation == "trigger.mode")
            { State.TriggerModeId = options[0].Value; PrepareTriggerCosts(State.ActiveTrigger); }
            else if (decision.Continuation == "trigger.target")
            { State.TriggerTargetId = options[0].Card.InstanceId; CommitTrigger(State.ActiveTrigger); }
            if (State.PendingDecision == null) BuildTriggerChain();
        }

        void ContinueAfterTriggers()
        {
            if (State.ContinuationAfterTriggers == "end.turn" && State.Chain.Count == 0 && State.PendingDecision == null)
            { State.ContinuationAfterTriggers = ""; FinishEndPhase(); }
        }
    }
}
