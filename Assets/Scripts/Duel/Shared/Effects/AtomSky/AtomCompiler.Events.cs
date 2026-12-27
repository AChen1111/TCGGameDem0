using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        static readonly string[] SkyConditions =
        {
            "TriggeredSet", "OnlyExtraRaceThisTurn", "CanFreeExtraZone", "OpponentActivatedMonster",
            "OpponentActivatedInMain", "ChainMonsterAttackAtLeast"
        };
        static readonly string[] SkyTriggers =
        {
            "SelfLinkSummoned", "SelfSummonedExceptFlip", "SelfBattleDestroyed", "SelfFieldSpellSentByEffect",
            "OtherSummonedExceptFlip", "OwnLinkRemovedByOpponent", "OpponentExtraMonsterRemoved",
            "SelfDamageStart", "AttackingMonsterDamageStart", "OwnEndAfterSummon", "EndPhaseStart",
            "OwnSpecialSummon", "SelfBattleDeclared"
        };
        static readonly string[] SkyPhases = { "OwnEndAfterSummon", "EndPhaseStart" };
        static readonly string[] SkyCosts = { "RestrictExtraSet", "SelectTargetPairs" };

        static bool IsSkyTerm(string term) => term == "FaceUpOrGrave" || term == "Link" ||
            term == "NormalBackrow" || term == "HasSummonPermission" ||
            term.StartsWith("CurrentName=", StringComparison.Ordinal) ||
            term.StartsWith("CurrentAttack>=", StringComparison.Ordinal) ||
            term.StartsWith("CurrentAttack<=", StringComparison.Ordinal);

        static Func<EffectContext, DuelCardState, bool> CompileSkyTerm(string term)
        {
            if (term == "FaceUpOrGrave") return (c, x) => x.Zone == DuelZone.Graveyard ||
                x.Position != CardPosition.FaceDown && x.Position != CardPosition.FaceDownDefense;
            if (term == "Link") return (c, x) => c.Catalog.Get(x.DefinitionId).MonsterType == RuleMonsterType.Link;
            if (term == "HasSummonPermission") return (c, x) => c.Engine.CanSpecialSummonConditions(x, c.Player);
            if (term == "NormalBackrow") return (c, x) => c.Catalog.Get(x.DefinitionId).Kind != RuleCardKind.Monster &&
                c.Catalog.Get(x.DefinitionId).SpellTrapType == RuleSpellTrapType.Normal;
            var parts = term.Split('=');
            if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int value))
                throw new FormatException("当前信息筛选值错误 " + term);
            switch (parts[0])
            {
                case "CurrentName": return (c, x) => x.CurrentNameId == parts[1];
                case "CurrentAttack>": return (c, x) => x.CurrentAtk >= value;
                case "CurrentAttack<": return (c, x) => x.CurrentAtk <= value;
                default: throw new FormatException("未知当前信息筛选 " + term);
            }
        }

        static bool AtEnd(EffectContext c, string kind) => c.State.Phase == DuelPhase.End &&
            (kind == "EndPhaseStart" || c.State.TurnPlayer == c.Player && c.Source.SummonedTurn == c.State.Turn);

        // 结束阶段允许条件在进入该阶段后才满足，仍由引擎的次数策略限制再次发动。
        sealed class EndPhaseInstanceHandler : LimitedTriggerHandler, IPhaseAbility, IActivationInstanceUsageLimit
        {
            readonly string m_kind;
            public EndPhaseInstanceHandler(ActivationPlan plan, Func<EffectContext, DuelEvent, bool> trigger, string kind)
                : base(plan, trigger)
            {
                if (plan.Limit != 1) throw new FormatException(plan.Id + " 结束阶段的每实例能力需指定限次 1");
                m_kind = kind;
            }
            public bool AllowsPhase(EffectContext c) => AtEnd(c, m_kind);
        }

        static bool RemovedBy(EffectContext c, DuelEvent f, int effectPlayer) =>
            f.Kind == DuelEventKind.Destroyed && f.Cause == MoveCause.Battle ||
            f.Kind == DuelEventKind.Moved && f.Cause == MoveCause.Effect && f.EffectPlayer == effectPlayer &&
            f.To != DuelZone.Monster && f.To != DuelZone.ExtraMonster && f.To != DuelZone.SpellTrap && f.To != DuelZone.Field;

        static Func<EffectContext, DuelEvent, bool> CompileSkyTrigger(AtomProgram program)
        {
            switch (program.Trigger)
            {
                case "SelfLinkSummoned": return (c, f) => f.Kind == DuelEventKind.Summoned && f.Card.Equals(c.SourceRef)
                    && f.SummonMethod == SummonMethod.Link;
                case "SelfSummonedExceptFlip": return (c, f) => f.Kind == DuelEventKind.Summoned && f.Card.Equals(c.SourceRef)
                    && f.SummonMethod != SummonMethod.Flip;
                case "SelfBattleDestroyed": return (c, f) => f.Kind == DuelEventKind.Destroyed && f.Card.Equals(c.SourceRef)
                    && f.Cause == MoveCause.Battle;
                case "SelfFieldSpellSentByEffect": return (c, f) => f.Kind == DuelEventKind.Moved && f.Card.Equals(c.SourceRef)
                    && f.To == DuelZone.Graveyard && f.Before.Zone == DuelZone.Field && f.Cause == MoveCause.Effect;
                case "OtherSummonedExceptFlip": return (c, f) => f.Kind == DuelEventKind.Summoned && f.SummonMethod != SummonMethod.Flip
                    && c.Catalog.Get(f.DefinitionId).OriginalNameId != c.Catalog.Get(c.Source.DefinitionId).OriginalNameId;
                case "OwnSpecialSummon": return (c, f) => f.Kind == DuelEventKind.Summoned && f.After.Controller == c.Player
                    && f.SummonMethod != SummonMethod.Normal && f.SummonMethod != SummonMethod.Flip;
                case "SelfBattleDeclared": return (c, f) => f.Kind == DuelEventKind.AttackDeclared && f.BattleTarget.InstanceId != 0
                    && (f.BattleAttacker.Equals(c.SourceRef) || f.BattleTarget.Equals(c.SourceRef));
                case "OwnLinkRemovedByOpponent": return (c, f) => RemovedBy(c, f, 1 - c.Player) && f.Before is CardLastKnown
                    && f.Before.Controller == c.Player && c.Catalog.Get(f.Before.DefinitionId).MonsterType == RuleMonsterType.Link
                    && (f.Cause == MoveCause.Battle || f.Before.Zone == DuelZone.Monster || f.Before.Zone == DuelZone.ExtraMonster);
                case "OpponentExtraMonsterRemoved": return (c, f) => RemovedBy(c, f, c.Player) && f.Before is CardLastKnown
                    && f.Before.Controller != c.Player && f.Before.Zone == DuelZone.ExtraMonster;
                case "SelfDamageStart":
                case "AttackingMonsterDamageStart":
                    bool attackOnly = program.Trigger == "AttackingMonsterDamageStart";
                    return (c, f) => f.Kind == DuelEventKind.BattleStepChanged && f.Amount == (int)BattleStep.DamageStart
                        && f.BattleTarget.InstanceId != 0 && (f.BattleAttacker.Equals(c.SourceRef)
                            || !attackOnly && f.BattleTarget.Equals(c.SourceRef));
                case "OwnEndAfterSummon": return (c, f) => AtEnd(c, "OwnEndAfterSummon")
                    && (f.Kind == DuelEventKind.PhaseChanged && f.Detail == nameof(DuelPhase.End)
                        || f.Kind == DuelEventKind.Summoned && f.Card.Equals(c.SourceRef));
                case "EndPhaseStart": return (c, f) => f.Kind == DuelEventKind.PhaseChanged && f.PhaseAtEvent == DuelPhase.End;
                default: throw new FormatException("未知诱发条件 " + program.Trigger);
            }
        }

        static Func<EffectContext, bool> CompileSkyCondition(AtomNode node)
        {
            int value = node.Value;
            switch (node.Op)
            {
                case "TriggeredSet" when value > 0:
                    // 私有区域的诱发通过事件检查点后，开放发动窗口会用无事件上下文再次检查。
                    return c => !(c.TriggerEvent is DuelEvent fact) || c.Catalog.Get(fact.DefinitionId).BelongsTo(value);
                case "OpponentActivatedMonster": return c => TacticsConditions.OpponentActivatedMonster(c, false);
                case "OpponentActivatedInMain": return c => TacticsConditions.OpponentActivatedMonster(c, true);
                case "ChainMonsterAttackAtLeast" when value > 0:
                    return c => c.State.Chain.Count > 0 && c.State.Chain.Last().ActivationKind == RuleCardKind.Monster
                        && (c.State.Chain.Last().ActivationSource.Zone == DuelZone.Monster
                            || c.State.Chain.Last().ActivationSource.Zone == DuelZone.ExtraMonster)
                        && c.State.Chain.Last().ActivationSource.Attack >= value;
                case "OnlyExtraRaceThisTurn" when value > 0:
                    return c => !c.State.TurnFacts.Any(f => f.Kind == DuelEventKind.Summoned && f.Player == c.Player
                        && f.From == DuelZone.ExtraDeck && c.Catalog.Get(f.DefinitionId).Race != value);
                case "CanFreeExtraZone":
                    var sacrifice = CompileSelector(node.Subject, node.Filter);
                    return c => sacrifice(c).Any(x => x.Zone == DuelZone.ExtraMonster)
                        || !c.State.Cards.Any(x => x.Controller == c.Player && x.Zone == DuelZone.ExtraMonster) &&
                            Enumerable.Range(0, 2).Any(slot => !c.State.Cards.Any(x => x.Zone == DuelZone.ExtraMonster && x.Slot == slot));
                default: throw new FormatException("未知条件或范围 " + node.Op);
            }
        }

        sealed class RestrictExtraSetCost : IActivationCost
        {
            readonly int m_value;
            internal RestrictExtraSetCost(int value) => m_value = value;
            public int MinCosts => 0;
            public int MaxCosts => 0;
            public int DeckCardsConsumed => 0;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) => Array.Empty<DuelCardState>();
            public bool CanPay(EffectContext c) => true;
            public string Validate(EffectContext c, DuelCommand command) => "";
            public void Pay(EffectContext c, DuelCommand command, DuelChainLink link) =>
                c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.OnlyExtraDeckSet, Player = c.Player, Value = m_value,
                    ExpiresTurn = c.State.Turn, RemoveIfActivationNegated = true,
                    ChainId = c.State.CurrentChainId, ResponseToLink = link.Number });
        }

        static IActivationCost CompileSkyCost(AtomNode node)
        {
            if (node.Op == "SelectTargetPairs") return new PairTargets(node);
            if (node.Op != "RestrictExtraSet" || node.Value < 1 || node.Duration != "Turn")
                throw new FormatException("额外卡组系列限制需指定本回合及允许系列");
            return new RestrictExtraSetCost(node.Value);
        }

    }
}
