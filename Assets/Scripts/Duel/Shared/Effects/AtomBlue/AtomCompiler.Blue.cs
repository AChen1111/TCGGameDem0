using System;
using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    /// <summary>扩展原子共享选择区、筛选与结算操作，不依赖具体卡号。</summary>
    public static partial class AtomCompiler
    {
        sealed class EquipmentTargetsHandler : LimitedHandler, IActivationInstanceUsageLimit, IActivationSelectedTargets
        {
            public EquipmentTargetsHandler(ActivationPlan plan) : base(plan)
            {
                if (plan.RequiresTarget || plan.Limit <= 0)
                    throw new FormatException(plan.Id + " 选择装备卡不能同时指定其他目标，且需配置实例次数");
            }
        }
        static readonly string[] BlueOperations =
        {
            "TopDeck", "BanishMatchingGraves", "PreventDestruction", "BanishBattleTarget", "Attach",
            "TakeControl", "ChooseEventAttack", "ChooseHandOrMaterial", "TributeAny", "DestroyByTributeCount",
            "RedirectAttack", "RenameAsSource", "DelayedDestroy"
        };
        static readonly string[] BlueConditions =
        {
            "ChainResponse", "HasNotAttacked", "OpponentAttack", "SummonedBy", "HasOpenMonsterSlot",
            "OpponentLevelAtCalculation", "SummonOrOpponentLevel"
        };
        static readonly string[] BlueTriggers =
        {
            "SelfNormalOrSpecialSummoned", "SpecialSummoned", "SelfAttackedDamageEnd",
            "SelfBattleCalculation", "OwnOtherXyzDestroyed", "SelfXyzDestroyedByOpponent"
        };
        static readonly string[] BlueCosts = { "ForbidAttack", "RestrictDirectAttack", "SelectEquips", "RemoveCounters" };
        static readonly string[] BlueContinuous = { "SetName", "TreatAsNormal", "DestroyReplacement" };
        static readonly string[] BlueScopes =
        {
            "OwnHandAndMonsters", "OpponentMonsterZones", "OpponentBackRow"
        };
        static readonly string[] BlueFilters =
        {
            "SpecialSummoned", "MonsterZone", "SpellTrapZone", "CanChangeControl", "OpponentControlled",
            "Xyz", "Synchro", "NotFaceDownDefense"
        };

        static bool MonsterZone(DuelCardState card) => card.Zone == DuelZone.Monster || card.Zone == DuelZone.ExtraMonster;
        static bool SpellTrapZone(DuelCardState card) => card.Zone == DuelZone.SpellTrap || card.Zone == DuelZone.Field;

        static Func<EffectContext, IEnumerable<DuelCardState>> CompileBlueScope(string subject) => subject switch
        {
            "OwnHandAndMonsters" => c => c.State.Cards.Where(x => x.Controller == c.Player && (x.Zone == DuelZone.Hand || MonsterZone(x))),
            "OpponentMonsterZones" => c => c.State.Cards.Where(x => x.Controller != c.Player && MonsterZone(x)),
            "OpponentBackRow" => c => c.State.Cards.Where(x => x.Controller != c.Player && SpellTrapZone(x)),
            _ => throw new FormatException("未知选卡区域 " + subject)
        };
        static bool IsBlueFilter(string term) => BlueFilters.Contains(term);
        static Func<EffectContext, DuelCardState, bool> CompileBlueFilter(string term)
        {
            return term switch
            {
                "MonsterZone" => (c, x) => MonsterZone(x),
                "SpellTrapZone" => (c, x) => SpellTrapZone(x),
                "NotFaceDownDefense" => (c, x) => x.Position != CardPosition.FaceDownDefense,
                "OpponentControlled" => (c, x) => x.Controller != c.Player,
                "CanChangeControl" => (c, x) => c.Engine.Rules.Get(x.DefinitionId).AllowsMonsterZoneEntry(x, c.Player, c.State, c.Catalog),
                "SpecialSummoned" => (c, x) => x.SummonedTurn > 0 && x.SummonMethod != SummonMethod.Normal && x.SummonMethod != SummonMethod.Flip,
                "Xyz" => (c, x) => c.Catalog.Get(x.DefinitionId).MonsterType == RuleMonsterType.Xyz,
                "Synchro" => (c, x) => c.Catalog.Get(x.DefinitionId).MonsterType == RuleMonsterType.Synchro,
                _ => throw new FormatException("未知筛选条件 " + term)
            };
        }

        static DuelCardState BattleOpponent(EffectContext c, DuelEvent fact)
        {
            var reference = fact.BattleAttacker.Equals(c.SourceRef) ? fact.BattleTarget : fact.BattleAttacker;
            return c.State.Cards.FirstOrDefault(x => x.Ref.Equals(reference) && MonsterZone(x) && x.Controller != c.Player);
        }

        static bool DestroyedOtherXyz(EffectContext c, DuelEvent fact) => fact.Kind == DuelEventKind.Destroyed
            && (fact.Cause == MoveCause.Battle || fact.Cause == MoveCause.Effect)
            && fact.Before != null && fact.Before.Controller == c.Player && fact.Before.Ref.InstanceId != c.Source.InstanceId
            && (fact.Before.Position == CardPosition.FaceUpAttack || fact.Before.Position == CardPosition.FaceUpDefense)
            && c.Catalog.Get(fact.Before.DefinitionId).MonsterType == RuleMonsterType.Xyz;

        static Func<EffectContext, DuelEvent, bool> CompileBlueTrigger(AtomProgram program) => program.Trigger switch
        {
            "SelfNormalOrSpecialSummoned" => (c, f) => f.Kind == DuelEventKind.Summoned && f.Card.Equals(c.SourceRef)
                && f.SummonMethod != SummonMethod.Flip,
            "SpecialSummoned" => (c, f) => f.Kind == DuelEventKind.Summoned
                && f.SummonMethod != SummonMethod.Normal && f.SummonMethod != SummonMethod.Flip,
            "SelfAttackedDamageEnd" => (c, f) => f.Kind == DuelEventKind.BattleStepChanged && f.Amount == (int)BattleStep.DamageEnd
                && f.BattleAttacker.Equals(c.SourceRef) && BattleOpponent(c, f) != null,
            "SelfBattleCalculation" => (c, f) => f.Kind == DuelEventKind.BattleStepChanged && f.Amount == (int)BattleStep.Calculation
                && (f.BattleAttacker.Equals(c.SourceRef) || f.BattleTarget.Equals(c.SourceRef)),
            "OwnOtherXyzDestroyed" => DestroyedOtherXyz,
            "SelfXyzDestroyedByOpponent" => (c, f) => f.Kind == DuelEventKind.Destroyed && f.Card.Equals(c.SourceRef)
                && f.Before != null && f.Before.SummonMethod == SummonMethod.Xyz && f.To == DuelZone.Graveyard
                && (f.Cause == MoveCause.Effect || f.Cause == MoveCause.Battle) && f.EffectPlayer != c.Player,
            _ => throw new FormatException("未知诱发时机 " + program.Trigger)
        };

        static IEnumerable<int> AvailableMonsterSlots(EffectContext c) => Enumerable.Range(0, 5)
            .Where(slot => !c.State.Cards.Any(card => card.Controller == c.Player && card.Zone == DuelZone.Monster && card.Slot == slot));

        static Func<EffectContext, bool> CompileBlueCondition(AtomNode node)
        {
            int level = node.Value;
            switch (node.Op)
            {
                case "HasNotAttacked": return c => c.Source.AttacksThisTurn == 0;
                case "HasOpenMonsterSlot": return c => AvailableMonsterSlots(c).Any();
                case "OpponentAttack": return c => c.State.BattleStep == BattleStep.Declaration && c.State.TurnPlayer != c.Player
                    && c.State.Cards.Any(x => x.Ref.Equals(c.State.Attacker) && x.Controller != c.Player);
                case "OpponentLevelAtCalculation" when level > 0:
                    return c => c.TriggerEvent is DuelEvent f && BattleOpponent(c, f) is DuelCardState other && other.CurrentLevel >= level;
                case "SummonOrOpponentLevel" when level > 0:
                    return c => c.TriggerEvent is DuelEvent f && (f.Card.Equals(c.SourceRef) ||
                        f.After != null && f.After.Controller != c.Player && f.After.Level >= level);
                case "SummonedBy":
                    var method = Named<SummonMethod>(node.Filter);
                    return c => c.Source.SummonMethod == method;
                case "ChainResponse":
                    var tests = node.Filter.Split(';').Select(CompileChainTest).ToArray();
                    return c => c.State.Chain.Count > 0 && tests.All(t => t(c, c.State.Chain[c.State.Chain.Count - 1]));
                default: throw new FormatException("未知发动条件 " + node.Op);
            }
        }

        static Func<EffectContext, DuelChainLink, bool> CompileChainTest(string term) => term switch
        {
            "Opponent" => (c, l) => l.Player != c.Player,
            "Monster" => (c, l) => l.ActivationKind == RuleCardKind.Monster,
            "Spell" => (c, l) => l.ActivationKind == RuleCardKind.Spell,
            "BackRow" => (c, l) => l.ActivationZone == DuelZone.SpellTrap || l.ActivationZone == DuelZone.Field,
            "Graveyard" => (c, l) => l.ActivationZone == DuelZone.Graveyard,
            "Other" => (c, l) => l.Source.InstanceId != c.Source.InstanceId,
            "OtherName" => (c, l) => c.Card(l.Source.InstanceId).CurrentNameId != c.Catalog.Get(c.Source.DefinitionId).OriginalNameId,
            _ => throw new FormatException("未知响应条件 " + term)
        };
        sealed class AttackRestriction : IActivationCost
        {
            readonly EffectRecordKind m_kind;
            public AttackRestriction(EffectRecordKind kind) => m_kind = kind;
            public int MinCosts => 0;
            public int MaxCosts => 0;
            public int DeckCardsConsumed => 0;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) => Array.Empty<DuelCardState>();
            public bool CanPay(EffectContext c) => true;
            public string Validate(EffectContext c, DuelCommand command) => "";
            public void Pay(EffectContext c, DuelCommand command, DuelChainLink link)
            {
                var record = new DuelEffectRecord { Kind = m_kind, Player = c.Player, ExpiresTurn = c.State.Turn };
                if (m_kind == EffectRecordKind.CannotDirectAttack) record.Cards.Add(c.SourceRef);
                else record.Target = c.SourceRef;
                c.AddEffect(record);
            }
        }

        static IActivationCost CompileBlueCost(AtomNode node) => node.Op switch
        {
            "ForbidAttack" => new AttackRestriction(EffectRecordKind.CannotAttack),
            "RestrictDirectAttack" => new AttackRestriction(EffectRecordKind.CannotDirectAttack),
            "SelectEquips" when node.Value > 0 => new EquipSelection(node.Value),
            "RemoveCounters" when node.Filter.Length > 0 && (node.Value == 1 || node.Value == 2)
                => new CounterCost(node.Filter, node.Value),
            _ => throw new FormatException("代价参数无效：" + node.Op)
        };

        static AtomStep CompileBlueAction(AtomNode node)
        {
            switch (node.Op)
            {
                case "Attach" when node.Subject == "Target" || node.Subject == "ChainSource": return CompileAttach(node);
                case "TakeControl" when node.Duration == "Turn": return CompileControl(node);
                case "ChooseEventAttack": return CompileChooseEventAttack(node);
                case "ChooseHandOrMaterial" when node.Subject == "Selected": return CompileChooseHandOrMaterial();
                case "TributeAny": return CompileTributeAny(node);
                case "DestroyByTributeCount": return CompileDestroyByTribute(node);
                case "RedirectAttack":
                    return new AtomStep { Execute = (c, link) =>
                    {
                        if (SourceMonster(c)) c.Engine.RedirectAttack(c.Source, true);
                        return true;
                    }};
            }
            if (node.Op == "BanishBattleTarget")
                return new AtomStep { Execute = (c, link) =>
                {
                    if (BattleOpponent(c, link.TriggerEvent) is DuelCardState other && c.IsAffected(other))
                        c.Move(other, DuelZone.Banished);
                    return true;
                }};
            var select = ResolveTargets(node);
            switch (node.Op)
            {
                case "DelayedDestroy" when node.Duration == "Turn":
                case "RenameAsSource" when node.Duration == "Turn":
                    bool rename = node.Op == "RenameAsSource";
                    return new AtomStep { Execute = (c, link) =>
                    {
                        foreach (var card in select(c, link).ToArray())
                            c.AddEffect(new DuelEffectRecord { Kind = rename ? EffectRecordKind.SetName : EffectRecordKind.DelayedDestroy,
                                Target = card.Ref, NameId = rename ? c.Source.DefinitionId : "", Player = rename ? -1 : c.Player,
                                ExpiresTurn = c.State.Turn });
                        return true;
                    }};
                case "TopDeck":
                    return new AtomStep { Execute = (c, link) =>
                    {
                        foreach (var card in select(c, link).Where(c.IsAffected).ToArray())
                        {
                            c.Move(card, c.Catalog.Get(card.DefinitionId).IsExtra ? DuelZone.ExtraDeck : DuelZone.Deck, CardPosition.FaceDown);
                            if (card.Zone != DuelZone.Deck) continue;
                            var deck = c.State.Players[card.Owner].Deck;
                            deck.Remove(card.InstanceId);
                            deck.Insert(0, card.InstanceId);
                        }
                        return true;
                    }};
                case "BanishMatchingGraves":
                    return new AtomStep { Categories = EffectCategories.BanishFromGraveyard, Execute = (c, link) =>
                    {
                        foreach (var card in select(c, link).Where(c.IsAffected).ToArray())
                        {
                            string id = c.Catalog.Get(card.DefinitionId).OriginalNameId;
                            c.Move(card, DuelZone.Banished);
                            foreach (var other in Owned(c, 1 - c.Player, DuelZone.Graveyard)
                                .Where(x => c.Catalog.Get(x.DefinitionId).OriginalNameId == id).ToArray())
                                if (c.IsAffected(other)) c.Move(other, DuelZone.Banished);
                        }
                        return true;
                    }};
                case "PreventDestruction" when node.Duration == "Turn" && node.Value > 0:
                    int remaining = node.Value;
                    return new AtomStep { Execute = (c, link) =>
                    {
                        foreach (var target in select(c, link).Where(c.IsAffected).ToArray())
                            c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.DestroyReplacement,
                                Target = target.Ref, Remaining = remaining, ExpiresTurn = c.State.Turn });
                        return true;
                    }};
                default: throw new FormatException("不可用的效果或持续时间：" + node.Op);
            }
        }
        static Action<EffectContext, IList<DuelEffectRecord>> CompileBlueCollection(AtomNode node)
        {
            string name = node.Filter;
            int value = node.Value;
            switch (node.Op)
            {
                case "SetName" when node.Subject == "Source" && name.Length == 8 && name.All(char.IsDigit):
                    return (c, output) => output.Add(new DuelEffectRecord { Kind = EffectRecordKind.SetName, Target = c.SourceRef, NameId = name });
                case "TreatAsNormal" when node.Subject == "Source":
                    return (c, output) => output.Add(new DuelEffectRecord { Kind = EffectRecordKind.TreatAsNormal, Target = c.SourceRef, Value = 1 });
                case "DestroyReplacement" when node.Subject == "Self" && value > 0:
                    return (c, output) => output.Add(new DuelEffectRecord { Kind = EffectRecordKind.DestroyReplacement,
                        Source = c.SourceRef, Player = c.Source.Owner, Value = value, SourceDefinitionId = c.Source.DefinitionId });
                default: throw new FormatException("不支持的永续修正或参数 " + node.Op);
            }
        }
    }
}
