using System;
using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        static readonly string[] HeroOperations = { "BanishRandom", "DelayedSummon", "SearchDifferentName", "DestroyUpTo",
            "NameNegate", "NegateMovedName", "CopyMovedStats", "OnlySummonMethod", "InspectHand", "CompareHandAttack",
            "TransformByAttribute", "SummonIgnoringConditions", "SetFromGrave", "DestroyRandom", "ReturnToExtra",
            "SelectByCostCount", "ReviveAfterDetach", "SkipPhase", "SearchNamedMaterials",
            "ReturnGroup", "ReturnForExchange", "SummonDifferent", "ReturnFusionMaterials", "SummonPrepared" };
        static readonly string[] HeroCosts = { "OnlySpecialSummonSet", "ReleaseFromField", "SendAndBlockResponses" };
        static readonly string[] HeroConditions = { "OnlySummonedSet", "SummonModifiersActive", "UsedNormalMaterial" };
        static readonly string[] HeroTriggers =
        {
            "OpponentAddedOutsideDraw", "SelfDestroyedByBattleOrEffect",
            "SelfDestroyedByOpponent", "ProperFusionDestroyed", "DestroyedInBattleBySelf",
            "SelfBattledAfterCalculation", "LinkedSummon", "EndOnField"
        };

        static Func<EffectContext, DuelEvent, bool> CompileHeroTrigger(AtomProgram program)
        {
            switch (program.Trigger)
            {
                case "EndOnField":
                    return (c, f) => f.PhaseAtEvent == DuelPhase.End && (f.Kind == DuelEventKind.PhaseChanged
                        || f.Card.Equals(c.SourceRef) && (f.Kind == DuelEventKind.Summoned
                        || f.Kind == DuelEventKind.Moved && (f.To == DuelZone.Monster || f.To == DuelZone.ExtraMonster)));
                case "OpponentAddedOutsideDraw":
                    return (c, f) => f.Kind == DuelEventKind.Moved && f.From == DuelZone.Deck && f.To == DuelZone.Hand
                        && f.Player == 1 - c.Player && c.State.Phase != DuelPhase.Draw;
                case "SelfDestroyedByBattleOrEffect":
                    return (c, f) => f.Kind == DuelEventKind.Destroyed && f.Card.Equals(c.SourceRef)
                        && (f.Cause == MoveCause.Battle || f.Cause == MoveCause.Effect);
                case "SelfDestroyedByOpponent":
                    return (c, f) => f.Kind == DuelEventKind.Destroyed && f.Card.Equals(c.SourceRef) && f.To == DuelZone.Graveyard
                        && (f.Cause == MoveCause.Battle || f.Cause == MoveCause.Effect && f.EffectPlayer == 1 - f.Before.Controller);
                case "LinkedSummon":
                    return (c, f) => f.Kind == DuelEventKind.Summoned && f.Player == c.Player && f.SummonMethod != SummonMethod.Flip
                        && c.Engine.LinkedMonsters(c.Source).Any(x => x.Ref.Equals(f.Card));
                case "ProperFusionDestroyed":
                    return (c, f) => f.Kind == DuelEventKind.Destroyed && f.Card.Equals(c.SourceRef)
                        && f.Before.SummonMethod == SummonMethod.Fusion && f.Before.ProperlySummoned;
                case "DestroyedInBattleBySelf":
                    return (c, f) => f.Kind == DuelEventKind.Destroyed && f.Cause == MoveCause.Battle
                        && f.Card.InstanceId != c.Source.InstanceId &&
                        (f.BattleAttacker.InstanceId == c.Source.InstanceId && f.BattleTarget.InstanceId == f.Card.InstanceId
                        || f.BattleTarget.InstanceId == c.Source.InstanceId && f.BattleAttacker.InstanceId == f.Card.InstanceId);
                case "SelfBattledAfterCalculation":
                    return (c, f) => f.Kind == DuelEventKind.BattleStepChanged && f.Amount == (int)BattleStep.AfterCalculation
                        && f.BattleTarget.InstanceId != 0 && (f.BattleAttacker.Equals(c.SourceRef) || f.BattleTarget.Equals(c.SourceRef));
                default: throw new FormatException("未知事件类型 " + program.Trigger);
            }
        }

        static Func<EffectContext, bool> CompileHeroCondition(AtomNode node)
        {
            switch (node.Op)
            {
                case "OnlySummonedSet" when node.Value > 0:
                    return c => !c.State.TurnFacts.Any(f => f.Kind == DuelEventKind.Summoned && f.Player == c.Player
                        && f.SummonMethod != SummonMethod.Normal && f.SummonMethod != SummonMethod.Flip
                        && !c.Catalog.Get(f.DefinitionId).BelongsTo(node.Value));
                case "SummonModifiersActive": return c => !c.Source.SummonModifiersSuppressed;
                case "UsedNormalMaterial":
                    return c => c.Source.SummonMethod == SummonMethod.Fusion &&
                        c.Source.SummonMaterialDefinitions.Any(id => c.Catalog.Get(id).IsNormal);
                default: throw new FormatException("未知条件或缺少系列编号 " + node.Op);
            }
        }

        static IActivationCost CompileHeroCost(AtomNode node)
        {
            if (node.Op == "SendAndBlockResponses") return new ResponseCost(node);
            if (node.Op == "OnlySpecialSummonSet" && node.Value > 0)
                return new SeriesRestriction(node.Value);
            if (node.Op == "ReleaseFromField" && node.Value > 0)
                return new ReleaseCost(CompileSelector(node.Subject, node.Filter), node.Value);
            throw new FormatException("限制或解放需要指定系列编号 " + node.Op);
        }

        sealed class SeriesRestriction : IActivationCost
        {
            readonly int m_set;
            public SeriesRestriction(int set) => m_set = set;
            public int MinCosts => 0;
            public int MaxCosts => 0;
            public int DeckCardsConsumed => 0;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) => Array.Empty<DuelCardState>();
            public bool CanPay(EffectContext c) => true;
            public string Validate(EffectContext c, DuelCommand command) => "";
            public void Pay(EffectContext c, DuelCommand command, DuelChainLink link) =>
                c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.OnlySpecialSummonSet, Player = c.Player,
                    Value = m_set, ExpiresTurn = c.State.Turn });
        }

        sealed class ReleaseCost : IActivationCost
        {
            readonly int m_searchSet;
            readonly Func<EffectContext, IEnumerable<DuelCardState>> m_choices;
            public ReleaseCost(Func<EffectContext, IEnumerable<DuelCardState>> choices, int searchSet)
            { m_choices = choices; m_searchSet = searchSet; }
            public int MinCosts => 1;
            public int MaxCosts => 1;
            public int DeckCardsConsumed => 0;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) => m_choices(c).Where(DuelEngine.OnField);
            public bool CanPay(EffectContext c) => CostCandidates(c).Any();
            public string Validate(EffectContext c, DuelCommand command)
            {
                if (command.Cards.Length != 1 || !CostCandidates(c).Any(x => x.InstanceId == command.Cards[0]))
                    return "INVALID_TRIBUTE";
                var tribute = c.Card(command.Cards[0]);
                string name = c.Catalog.Get(tribute.DefinitionId).OriginalNameId;
                return c.Deck.Any(x => c.Catalog.Get(x.DefinitionId).BelongsTo(m_searchSet) &&
                    c.Catalog.Get(x.DefinitionId).OriginalNameId != name) ? "" : "NO_DIFFERENT_HERO";
            }
            public void Pay(EffectContext c, DuelCommand command, DuelChainLink link)
            {
                var card = c.Card(command.Cards[0]);
                link.Costs.Add(card.Ref);
                link.StringValues["atom.releasedName"] = c.Catalog.Get(card.DefinitionId).OriginalNameId;
                c.MoveAsCost(card, DuelZone.Graveyard);
            }
        }

        static AtomStep CompileHeroAction(AtomNode node)
        {
            switch (node.Op)
            {
                case "NameNegate": return CompileNameNegate(false, node.Value, node.Duration);
                case "ReturnGroup": return CompileReturnGroup(node);
                case "ReturnForExchange": return CompileReturnForExchange(node);
                case "SummonDifferent" when node.Subject == "OwnDeck" && node.Condition == "Moved":
                    return CompileSummonDifferent(node);
                case "ReturnFusionMaterials" when node.Subject == "OwnExtraDeck" && node.Value > 0 && node.Value <= 5:
                    return CompileFusionReturn(node);
                case "SummonPrepared" when node.Condition == "Moved": return CompileSummonPrepared(node);
                case "SelectByCostCount": return CompileGroupSelection(node);
                case "ReviveAfterDetach": return CompileReviveAfterDetach(node);
                case "SkipPhase": return CompileSkip(node);
                case "SearchNamedMaterials" when node.Subject == "Selected" && node.Value > 0:
                    return CompileSearchMaterials(node);
                case "NegateMovedName": return CompileNameNegate(true, node.Value, node.Duration);
                case "CopyMovedStats": return CompileStatCopy();
                case "OnlySummonMethod" when node.Duration == "Turn":
                    var method = Named<SummonMethod>(node.Filter);
                    return new AtomStep { Execute = (c, link) =>
                    {
                        c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.OnlySummonMethod, Player = c.Player,
                            Value = (int)method, ExpiresTurn = c.State.Turn });
                        return true;
                    }};
                case "InspectHand" when node.Subject == "OpponentHand": return CompileInspect(node);
                case "CompareHandAttack" when node.Value > 0: return CompileCompare(node);
                case "TransformByAttribute" when node.Subject == "Target": return CompileByAttribute(node);
                case "SummonIgnoringConditions": return CompileSummonIgnoringConditions(node);
                case "SetFromGrave" when node.Subject == "Target": return CompileSetFromGrave();
                case "ReturnToExtra" when node.Subject == "Source":
                    return new AtomStep { Execute = (c, link) =>
                    {
                        if (SourceMonster(c)) c.Move(c.Source, DuelZone.ExtraDeck);
                        return true;
                    }};
                case "DestroyUpTo" when node.Value > 0:
                    var count = CompileValue(node);
                    var field = CompileSelector(node.Subject, node.Filter);
                    string prompt = node.Prompt;
                    return new AtomStep
                    {
                        CanActivate = c => field(c).Any(),
                        Execute = (c, link) =>
                        {
                            const string pending = "atom.destroy.selecting";
                            if (!link.Values.ContainsKey(pending))
                            {
                                var options = field(c).ToArray();
                                int max = Math.Min(options.Length, count(c, link));
                                if (max < 1) return true;
                                link.Values[pending] = 1;
                                c.SelectCards(link, options, prompt, 1, max);
                                return false;
                            }
                            // 破坏替代的恢复点由外层步骤区分，已开始的操作使用首次选择的对象。
                            var op = c.DestroyMany(link, link.Selected.Select(c.Card), link.Step);
                            if (!op.Completed) return false;
                            link.Values.Remove(pending);
                            return true;
                        }
                    };
                case "DestroyRandom":
                case "BanishRandom":
                    bool destroy = node.Op == "DestroyRandom";
                    var candidates = CompileSelector(node.Subject, node.Filter);
                    return new AtomStep { Execute = (c, link) =>
                    {
                        var cards = candidates(c).OrderBy(x => x.InstanceId).ToArray();
                        if (cards.Length == 0) return true;
                        if (destroy)
                        {
                            if (!link.Values.ContainsKey("atom.random.target"))
                                link.Values["atom.random.target"] = cards[c.Engine.NextRandom((uint)cards.Length)].InstanceId;
                            var chosen = c.Card(link.Values["atom.random.target"]);
                            if (!c.DestroyMany(link, new[] { chosen }, link.Step).Completed) return false;
                            link.Values.Remove("atom.random.target");
                        }
                        else c.Move(cards[c.Engine.NextRandom((uint)cards.Length)], DuelZone.Banished);
                        return true;
                    }};
                case "DelayedSummon" when node.Subject == "Self" && node.Value > 0 && node.Duration == "NextTurn":
                    int set = node.Value;
                    return new AtomStep { Categories = EffectCategories.SpecialSummonFromGraveyard, Execute = (c, link) =>
                    {
                        c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.DelayedSummon, Player = c.Player,
                            Value = set, ExpiresTurn = c.State.Turn + 1, ExpiresPhase = DuelPhase.Standby });
                        return true;
                    }};
                case "SearchDifferentName" when node.Subject == "OwnDeck":
                    var select = CompileSelector(node.Subject, node.Filter);
                    return new AtomStep
                    {
                        Categories = EffectCategories.AddFromDeckToHand,
                        CanActivate = c => !c.Engine.HasEffect(EffectRecordKind.PreventDeckToHand, c.Player) && select(c).Any(),
                        Execute = (c, link) => ResumeFlow(c, link, cursor => HeroChoiceOperations.SelectAndMove(c, cursor,
                            select(c).Where(x => c.Catalog.Get(x.DefinitionId).OriginalNameId != link.StringValues["atom.releasedName"]),
                            DuelZone.Hand))
                    };
                default: throw new FormatException("非法效果、对象或期限：" + node.Op);
            }
        }

        static IEnumerable<DuelCardState> MaskedChoices(EffectContext c, int attribute) =>
            Owned(c, c.Player, DuelZone.ExtraDeck).Where(card => c.Catalog.Get(card.DefinitionId).BelongsTo(0xa008)
                && (c.Catalog.Get(card.DefinitionId).Attribute & attribute) != 0
                && c.CanSpecialSummon(card, c.Player, method: SummonMethod.MaskChange));
    }
}
