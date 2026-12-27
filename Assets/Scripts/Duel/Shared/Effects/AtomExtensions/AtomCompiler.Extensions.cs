using System;
using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    // 处理时才选择的卡归当前链节所有。与发动时保存的 link.Targets 分开。
    public static partial class AtomCompiler
    {
        static readonly string[] ExtraOperations =
        {
            "SearchToHand", "SendChoiceToGrave", "AskIfCount", "SpecialSummonChoice", "RecoverTarget",
            "SpecialSummonTarget", "FusionSummon", "ShuffleFusion", "SummonDefenseChoice", "SpecialSummonSource",
            "PlaceCounter", "Tribute", "OnlySummonRace", "ReturnAtEnd", "DestroyRespondedSource", "DisallowDirectAttack",
            "StoreSelection", "SwapSelection", "BanishUntilEnd", "SelectDistinct", "OptionalSendMatching",
            "MillThenOptional", "Mode", "NegateSummonOrCard", "BanishRememberField", "SelectIfWasOnField", "SummonExtraZone"
        };
        static readonly string[] ExtraTriggers =
        {
            "SelfSummoned", "SelfSpecialSummoned", "SelfNonNormalSummoned", "SelfNormalSummoned",
            "SelfMovedToGraveyard", "SelfDestroyed", "BattleStart", "Main2Start",
            "AttackDeclared", "SelfAfterDamageCalculation", "OwnStandbyStart", "EndAfterSentToGrave",
            "StandbyStart", "EndStart", "SelfLeftFieldToGrave", "SelfTributedFromField", "OtherDragonReturnedToHand",
            "SelfDestroyedByBattleOrOpponent"
        };
        static readonly string[] ExtraConditions =
        {
            "OtherBattlingSet", "SelfSummonMethod", "ExtraMaterialUsed", "SummonedThisTurn", "ProperlySummoned",
            "OwnTurnOrOpponentPresent", "OpponentSummonsAtLeast", "HasSummonZone", "SummonZoneAfterTribute",
            "OpposingChain", "MonsterOrCardChain", "StatsAtLeast", "OncePerChain", "CanAddToHand", "SourceFaceDown"
        };

        static Func<EffectContext, DuelEvent, bool> CompileTrigger(AtomProgram program)
        {
            bool Summoned(EffectContext context, DuelEvent fact) =>
                fact.Kind == DuelEventKind.Summoned && fact.Card.Equals(context.SourceRef);

            switch (program.Trigger)
            {
                case "SelfSummoned": return Summoned;
                case "SelfNormalSummoned": return (c, f) => Summoned(c, f) && f.SummonMethod == SummonMethod.Normal;
                case "SelfNonNormalSummoned": return (c, f) => Summoned(c, f) && f.SummonMethod != SummonMethod.Normal;
                case "SelfSpecialSummoned": return (c, f) => Summoned(c, f)
                    && f.SummonMethod != SummonMethod.Normal && f.SummonMethod != SummonMethod.Flip;
                case "SelfMovedToGraveyard": return (c, f) => f.Kind == DuelEventKind.Moved
                    && f.Card.Equals(c.SourceRef) && f.To == DuelZone.Graveyard;
                case "SelfDestroyed": return (c, f) => f.Kind == DuelEventKind.Destroyed && f.Card.Equals(c.SourceRef);
                case "BattleStart": return (c, f) => f.Kind == DuelEventKind.PhaseChanged && f.Detail == nameof(DuelPhase.Battle);
                case "Main2Start": return (c, f) => f.Kind == DuelEventKind.PhaseChanged && f.Detail == nameof(DuelPhase.Main2);
                case "StandbyStart": return (c, f) => f.Kind == DuelEventKind.PhaseChanged && f.Detail == nameof(DuelPhase.Standby);
                case "EndStart": return (c, f) => f.Kind == DuelEventKind.PhaseChanged && f.Detail == nameof(DuelPhase.End);
                case "SelfLeftFieldToGrave": return DragonmaidFlow.LeftFieldToGrave;
                case "SelfTributedFromField": return (c, f) => DragonmaidFlow.LeftFieldToGrave(c, f) && f.Cause == MoveCause.Tribute;
                case "SelfDestroyedByBattleOrOpponent": return (c, f) => f.Kind == DuelEventKind.Destroyed
                    && f.Card.Equals(c.SourceRef) && f.Before is CardLastKnown before && before.Controller == c.Player
                    && (f.Cause == MoveCause.Battle || f.EffectPlayer >= 0 && f.EffectPlayer != c.Player);
                case "OtherDragonReturnedToHand": return (c, f) => f.Kind == DuelEventKind.Moved && f.To == DuelZone.Hand
                    && (f.From == DuelZone.Monster || f.From == DuelZone.ExtraMonster)
                    && f.Before.Controller == c.Player && !f.Before.Ref.Equals(c.SourceRef)
                    && (f.Before.Position == CardPosition.FaceUpAttack || f.Before.Position == CardPosition.FaceUpDefense)
                    && c.Catalog.Get(f.Before.DefinitionId).Race == DragonmaidFlow.Dragon;
                case "OwnStandbyStart": return (c, f) => f.Kind == DuelEventKind.PhaseChanged
                    && c.State.Phase == DuelPhase.Standby && c.State.TurnPlayer == c.Player;
                case "EndAfterSentToGrave": return (c, f) => c.State.Phase == DuelPhase.End
                    && (f.Kind == DuelEventKind.PhaseChanged || f.Kind == DuelEventKind.Moved
                        && f.Card.Equals(c.SourceRef) && f.To == DuelZone.Graveyard)
                    && c.State.TurnFacts.Any(e => e.Kind == DuelEventKind.Moved && e.To == DuelZone.Graveyard && e.Card.Equals(c.SourceRef));
                case "AttackDeclared": return (c, f) => f.Kind == DuelEventKind.AttackDeclared;
                case "SelfAfterDamageCalculation": return (c, f) => f.Kind == DuelEventKind.BattleStepChanged
                    && f.Amount == (int)BattleStep.AfterCalculation
                    && (f.BattleAttacker.Equals(c.SourceRef) || f.BattleTarget.Equals(c.SourceRef));
                default: throw new FormatException(program.Id + " 未知诱发时机 " + program.Trigger);
            }
        }

        static Func<EffectContext, bool> CompileExtraCondition(AtomNode node)
        {
            int value = node.Value;
            switch (node.Op)
            {
                case "OtherBattlingSet" when value > 0:
                    // 攻击宣言时的控制者与参战对象取自事件快照。
                    return c => c.TriggerEvent is DuelEvent fact && fact.Kind == DuelEventKind.AttackDeclared
                        && fact.PresentCards.Any(card => card.Controller == c.Player
                            && card.Ref.InstanceId != c.Source.InstanceId
                            && (card.Ref.Equals(fact.BattleAttacker) || card.Ref.Equals(fact.BattleTarget))
                            && c.Catalog.Get(card.DefinitionId).BelongsTo(value));
                case "SelfSummonMethod":
                    var method = Named<SummonMethod>(node.Filter);
                    return c => c.Source.SummonMethod == method;
                case "ExtraMaterialUsed": return c => c.Source.SummonMaterialDefinitions.Any(id => c.Catalog.Get(id).IsExtra);
                case "SummonedThisTurn": return c => c.Source.SummonedTurn == c.State.Turn;
                case "ProperlySummoned": return c => c.Source.ProperlySummoned;
                case "SourceFaceDown": return c => c.Source.Position == CardPosition.FaceDown;
                case "OwnTurnOrOpponentPresent": return c => c.State.TurnPlayer == c.Player
                    || HeroContinuousRule.Monsters(c, 1 - c.Player).Any();
                case "OpponentSummonsAtLeast" when value > 0:
                    return c => c.State.TurnFacts.Count(f => f.Kind == DuelEventKind.Summoned
                        && f.Detail != "flip" && f.Player != c.Player) >= value;
                case "HasSummonZone": return c => c.Engine.GetSpecialSummonDestinations(c.Source, c.Player).Count > 0;
                case "SummonZoneAfterTribute": return c => c.Engine.GetSpecialSummonDestinations(c.Source, c.Player).Count > 0
                    || HeroContinuousRule.Monsters(c, c.Player).Any(c.IsAffected);
                case "OpposingChain": return c => c.State.Chain.Count > 0 && c.State.Chain.Last().Player != c.Player;
                case "MonsterOrCardChain": return c => c.State.Chain.Count > 0
                    && (c.State.Chain.Last().ActivationKind == RuleCardKind.Monster || c.State.Chain.Last().IsCardActivation);
                case "StatsAtLeast" when value > 0: return c => c.Source.CurrentAtk >= value && c.Source.CurrentDef >= value;
                case "OncePerChain" when value > 0:
                    return c => c.State.Chain.All(l => l.AbilityId != c.Source.DefinitionId + "." + value);
                case "CanAddToHand": return c => !c.Engine.HasEffect(EffectRecordKind.PreventDeckToHand, c.Player);
                default: throw new FormatException("条件或参数无效 " + node.Op);
            }
        }

        static AtomStep CompileExtraAction(AtomNode node)
        {
            switch (node.Op)
            {
                case "SearchToHand": return CompileChoiceMove(node, DuelZone.Hand);
                case "SendChoiceToGrave": return CompileChoiceMove(node, DuelZone.Graveyard);
                case "SpecialSummonChoice": return CompileSummonChoice(node);
                case "SummonDefenseChoice": return CompileSummonChoice(node);
                case "SummonExtraZone": return CompileSummonChoice(node);
                case "AskIfCount": return CompileThresholdChoice(node);
                case "FusionSummon": return CompileFusion(node);
                case "ShuffleFusion": return CompileShuffleFusion(node);
                case "SpecialSummonTarget" when node.Subject == "Target": return CompileSummonTarget();
                case "RecoverTarget" when node.Subject == "Target" || node.Subject == "Selected":
                {
                    if (node.Condition != "" && node.Condition != "Always" && node.Condition != "Destroyed")
                        throw new FormatException(node.Op + " 只支持无条件或破坏成功");
                    var select = ResolveTargets(node);
                    bool afterDestruction = node.Condition == "Destroyed";
                    return new AtomStep
                    {
                        Categories = EffectCategories.AddFromGraveyardToHandDeckExtra,
                        Execute = (c, link) =>
                        {
                            if (afterDestruction && link.Values["atom.destroyed"] == 0) return true;
                            foreach (var target in select(c, link).Where(x => x.Zone == DuelZone.Graveyard).ToArray())
                                if (c.TryMove(target, DuelZone.Hand)) c.Reveal(target);
                            return true;
                        }
                    };
                }
                default: return CompileBoardAction(node);
            }
        }

        // 任意程序可串联多次检索、送墓及后续可选效果。每步只保存选择进度和实到数量。
        const string ChoicePending = "atom.choice.pending";
        const string MoveSucceeded = "atom.move.success";
        static bool PreviousMoveSucceeded(DuelChainLink link) =>
            link.Values.TryGetValue(MoveSucceeded, out int count) && count > 0;

        static AtomStep CompileChoiceMove(AtomNode node, DuelZone destination)
        {
            bool toHand = destination == DuelZone.Hand;
            if (node.Value < 0 || node.Condition != "" && node.Condition != "Always"
                && node.Condition != "Moved" && node.Condition != "ResolveOnly")
                throw new FormatException("选卡数量或条件无效 " + node.Op);
            int max = node.Value == 0 ? 1 : node.Value;
            bool afterSuccess = node.Condition == "Moved";
            bool needCandidates = node.Condition == "" || node.Condition == "Always";
            string prompt = node.Prompt.Length != 0 ? node.Prompt : toHand ? "选择加入手卡的卡" : "选择送去墓地的卡";
            var select = CompileSelector(node.Subject, node.Filter);
            IEnumerable<DuelCardState> Candidates(EffectContext c)
            {
                var cards = select(c);
                return toHand && c.Engine.HasEffect(EffectRecordKind.PreventDeckToHand, c.Player)
                    ? cards.Where(card => card.Zone != DuelZone.Deck) : cards;
            }

            var categories = EffectCategories.None;
            if (node.Subject == "OwnDeck" || node.Subject == "OwnDeckOrGraveyard" || node.Subject == "OwnHandOrDeck")
                categories |= toHand ? EffectCategories.AddFromDeckToHand : EffectCategories.SendDeckToGraveyard;
            if (toHand && (node.Subject == "OwnGraveyard" || node.Subject == "OwnDeckOrGraveyard"))
                categories |= EffectCategories.AddFromGraveyardToHandDeckExtra;
            return new AtomStep
            {
                Categories = categories,
                CanActivate = c => !needCandidates || Candidates(c).Any(),
                Execute = (c, link) =>
                {
                    if (!link.Values.Remove(ChoicePending))
                    {
                        if (afterSuccess && !PreviousMoveSucceeded(link)) return true;
                        link.Values[MoveSucceeded] = 0;
                        var candidates = Candidates(c).ToArray();
                        if (candidates.Length == 0) return true;
                        link.Values[ChoicePending] = 1;
                        c.SelectCards(link, candidates, prompt, 1, Math.Min(max, candidates.Length));
                        return false;
                    }
                    bool fromDeck = false;
                    foreach (int id in link.Selected)
                    {
                        var card = c.Card(id);
                        fromDeck |= card.Zone == DuelZone.Deck;
                        if (!c.TryMove(card, destination) || card.Zone != destination) continue;
                        if (toHand) c.Reveal(card);
                        link.Values[MoveSucceeded]++;
                    }
                    if (fromDeck) c.ShuffleDeck();
                    return true;
                }
            };
        }

        static AtomStep CompileThresholdChoice(AtomNode node)
        {
            if (node.Value < 0 || node.Condition != "" && node.Condition != "Always" && node.Condition != "Moved")
                throw new FormatException("可选行动的数量条件无效");
            int minimum = node.Value;
            bool afterSuccess = node.Condition == "Moved";
            var countCards = CompileSelector(node.Subject, node.Filter);
            var ask = CompileAction(new AtomNode { Op = "Ask", Prompt = node.Prompt });
            bool control = node.ValueFrom == "ControllableTarget";
            bool sourceSummoned = node.ValueFrom == "SourceSummoned";
            return new AtomStep
            {
                Execute = (c, link) =>
                {
                    if (!link.Values.ContainsKey("atom.asking") &&
                        (afterSuccess && !PreviousMoveSucceeded(link) || countCards(c).Count() < minimum
                            || sourceSummoned && c.Source.Zone != DuelZone.Monster
                            || control && (!AvailableMonsterSlots(c).Any() ||
                                !c.State.Cards.Any(x => link.Targets.Contains(x.Ref) && MonsterZone(x)
                                    && DuelEngine.IsPublic(x) && !x.CurrentNormal && c.IsAffected(x)))))
                    {
                        link.Values["atom.accepted"] = 0;
                        return true;
                    }
                    return ask.Execute(c, link);
                }
            };
        }

        // 子流程和外层原子共享数据、答复和能力编号，只有步骤编号彼此独立。
        static bool ResumeFlow(EffectContext context, DuelChainLink link, Action<DuelChainLink> advance)
        {
            const string key = "atom.substep";
            link.Values.TryGetValue(key, out int phase);
            var cursor = new DuelChainLink { AbilityId = link.AbilityId, Source = link.Source, Player = link.Player,
                Values = link.Values, Answers = link.Answers, Selected = link.Selected, Step = phase };
            advance(cursor);
            if (context.State.PendingDecision == null)
            {
                link.Values.Remove(key);
                return true;
            }
            link.Values[key] = cursor.Step;
            return false;
        }

        static AtomStep CompileFusion(AtomNode node)
        {
            if (node.Subject != "OwnHand" && node.Subject != "OwnGraveyard")
                throw new FormatException("融合素材范围需指定手牌或墓地，场上的怪兽始终可参与");
            var fusion = new FusionChoiceFlow(node.Subject == "OwnGraveyard", CompileFilter(node.Filter));
            return new AtomStep
            {
                Categories = fusion.Categories,
                CanActivate = fusion.CanActivate,
                Execute = (c, link) => ResumeFlow(c, link, cursor => fusion.Resolve(c, cursor))
            };
        }

        static AtomStep CompileShuffleFusion(AtomNode node)
        {
            var filters = node.Filter.Split(';').Select(Printed).ToArray();
            bool Matches(CardDefinition card) => card.MonsterType == RuleMonsterType.Fusion && filters.All(test => test(card));
            return new AtomStep
            {
                CanActivate = c => DragonmaidFlow.ShuffleFusionTargets(c, Matches).Any(),
                Execute = (c, link) => ResumeFlow(c, link, cursor => DragonmaidFlow.FusionShuffle(c, cursor, Matches))
            };
        }

        static AtomStep CompileSummonTarget() => new AtomStep
        {
            Categories = EffectCategories.SpecialSummonFromGraveyard,
            Execute = (c, link) =>
            {
                var target = c.State.Cards.FirstOrDefault(card =>
                    card.Ref.Equals(link.Targets[0]) && card.Zone == DuelZone.Graveyard);
                if (target == null || !c.CanSpecialSummon(target, c.Player)) return true;
                return ResumeFlow(c, link, cursor => EffectSummonFlow.Resume(c, cursor, target, 0));
            }
        };

        static AtomStep CompileSummonChoice(AtomNode node)
        {
            var select = CompileSelector(node.Subject, node.Filter);
            bool defense = node.Op == "SummonDefenseChoice";
            bool extra = node.Op == "SummonExtraZone";
            bool fromPrevious = node.ValueFrom == "SelectedLevel";
            bool resolveOnly = node.Condition == "ResolveOnly";
            bool moved = node.Condition == "Moved";
            if (!resolveOnly && !moved && node.Condition != "" && node.Condition != "Always")
                throw new FormatException("特殊召唤条件无效 " + node.Condition);
            if (node.ValueFrom != "" && !fromPrevious) throw new FormatException("特殊召唤等级来源无效");
            int distance = node.Value;
            string prompt = node.Prompt.Length != 0 ? node.Prompt : "选择特殊召唤的怪兽";
            IEnumerable<DuelCardState> Candidates(EffectContext c) => select(c)
                .Where(card => card.InstanceId != c.Source.InstanceId && c.CanSpecialSummon(card, c.Player)
                    && (!extra || c.Engine.GetSpecialSummonDestinations(card, c.Player).Any(slot => slot >= 5)));
            var categories = EffectCategories.None;
            if (node.Subject == "OwnDeck" || node.Subject == "OwnDeckOrGraveyard" || node.Subject == "OwnHandOrDeck")
                categories |= EffectCategories.SpecialSummonFromDeck;
            if (node.Subject == "OwnGraveyard" || node.Subject == "OwnHandOrGraveyard"
                || node.Subject == "OwnDeckOrGraveyard" || node.Subject == "OwnGraveyardOrBanished")
                categories |= EffectCategories.SpecialSummonFromGraveyard;
            return new AtomStep
            {
                Categories = categories,
                CanActivate = c => resolveOnly || moved || Candidates(c).Any(),
                Execute = (c, link) =>
                {
                    const string cardKey = "atom.summon.id";
                    const string deckKey = "atom.summon.fromDeck";
                    if (!link.Values.ContainsKey(cardKey))
                    {
                        int level = fromPrevious && link.Values["atom.selected"] > 0
                            ? c.Card(link.Values["atom.selected"]).CurrentLevel : 0;
                        link.Values["atom.selected"] = 0;
                        link.Values["atom.generation"] = 0;
                        if ((moved && !PreviousMoveSucceeded(link)) || (fromPrevious && level == 0)) return true;
                        var candidates = Candidates(c).Where(card => !fromPrevious ||
                            Math.Abs(c.Catalog.Get(card.DefinitionId).Level - level) == distance).ToArray();
                        if (candidates.Length == 0) return true;
                        link.Values[cardKey] = 0;
                        c.SelectCards(link, candidates, prompt);
                        return false;
                    }
                    if (link.Values[cardKey] == 0)
                    {
                        link.Values[cardKey] = link.Selected[0];
                        link.Values[deckKey] = c.Card(link.Selected[0]).Zone == DuelZone.Deck ? 1 : 0;
                    }
                    var summoned = c.Card(link.Values[cardKey]);
                    if (!ResumeFlow(c, link, cursor =>
                    {
                        if (defense)
                        {
                            cursor.Values["picked"] = summoned.InstanceId;
                            DragonmaidFlow.ResumeSummon(c, cursor, 0, true, SummonMethod.Effect);
                        }
                        else EffectSummonFlow.Resume(c, cursor, summoned, 0, extraOnly: extra);
                    }))
                        return false;
                    if (DuelEngine.OnField(summoned))
                    {
                        link.Values["atom.selected"] = summoned.InstanceId;
                        link.Values["atom.generation"] = summoned.Generation;
                    }
                    if (link.Values[deckKey] == 1) c.ShuffleDeck();
                    link.Values.Remove(cardKey);
                    link.Values.Remove(deckKey);
                    return true;
                }
            };
        }
    }
}
