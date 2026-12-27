using System;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        static AtomStep CompileBoardAction(AtomNode node)
        {
            switch (node.Op)
            {
                case "Mode":
                    // ModeHandler 会把程序拆成分支并删除标记节点。
                    return new AtomStep { Execute = (c, link) => throw new InvalidOperationException("虚拟模式节点不能作为结算动作") };
                case "NegateSummonOrCard": return CompileSummonResponse();
                case "BanishRememberField" when node.Subject == "Target":
                    return new AtomStep { Execute = (c, link) =>
                    {
                        var card = c.Card(link.Targets[0].InstanceId);
                        bool present = card.Ref.Equals(link.Targets[0]);
                        link.Values["atom.wasField"] = present && DuelEngine.OnField(card) ? 1 : 0;
                        if (present && c.IsAffected(card)) c.Move(card, DuelZone.Banished);
                        return true;
                    }};
                case "SelectIfWasOnField":
                {
                    var choice = CompileAction(new AtomNode { Op = "Select", Subject = node.Subject,
                        Filter = node.Filter, Prompt = node.Prompt });
                    return new AtomStep { Execute = (c, link) =>
                    {
                        if (link.Values["atom.wasField"] == 1) return choice.Execute(c, link);
                        link.Values["atom.selected"] = 0;
                        return true;
                    }};
                }
                case "SpecialSummonSource":
                    return new AtomStep {
                        Categories = node.Subject == "OwnGraveyard" ? EffectCategories.SpecialSummonFromGraveyard : EffectCategories.None,
                        Execute = (c, link) =>
                        !c.Source.Ref.Equals(link.Source) || !c.CanSpecialSummon(c.Source, c.Player)
                        || ResumeFlow(c, link, cursor => EffectSummonFlow.Resume(c, cursor, c.Source, 0)) };
                case "OnlySummonRace" when node.Value > 0:
                case "DisallowDirectAttack":
                {
                    var kind = node.Op == "OnlySummonRace" ? EffectRecordKind.OnlySummonRace : EffectRecordKind.CannotDirectAttack;
                    int value = node.Value;
                    return new AtomStep { Execute = (c, link) =>
                    {
                        c.AddEffect(new DuelEffectRecord { Kind = kind, Player = c.Player, Value = value, ExpiresTurn = c.State.Turn });
                        return true;
                    }};
                }
                case "Tribute":
                {
                    var targets = ResolveTargets(node);
                    return new AtomStep { Execute = (c, link) =>
                    {
                        foreach (var card in targets(c, link).Where(c.IsAffected).ToArray())
                            c.Move(card, DuelZone.Graveyard, cause: MoveCause.Tribute);
                        return true;
                    }};
                }
                case "PlaceCounter" when node.Value > 0 && node.ValueFrom.Length > 0:
                {
                    string key = node.ValueFrom;
                    int value = node.Value;
                    var targets = ResolveTargets(node);
                    return new AtomStep { Execute = (c, link) =>
                    {
                        foreach (var card in targets(c, link).Where(c.IsAffected).ToArray())
                        {
                            card.Counters.TryGetValue(key, out int count);
                            card.Counters[key] = checked(count + value);
                        }
                        c.Engine.RefreshCharacteristics();
                        return true;
                    }};
                }
                case "DestroyRespondedSource" when node.Subject == "ChainTop":
                    return new AtomStep { Execute = (c, link) =>
                    {
                        var previous = c.State.Chain.Single(x => x.Number == link.Values["responded-link"]);
                        if (previous.IsCardActivation) return true;
                        var source = c.State.Cards.Where(x => x.Ref.Equals(previous.Source) && DuelEngine.OnField(x));
                        return c.DestroyMany(link, source, link.Step).Completed;
                    }};
                case "ReturnAtEnd":
                case "BanishUntilEnd":
                {
                    bool banish = node.Op == "BanishUntilEnd";
                    bool opponentEnd = node.Duration == "OpponentEnd";
                    var targets = ResolveTargets(node);
                    return new AtomStep { Execute = (c, link) =>
                    {
                        foreach (var card in targets(c, link).Where(DuelEngine.OnField).ToArray())
                        {
                            int expires = c.State.Turn + (opponentEnd && c.State.TurnPlayer == c.Player ? 1 : 0);
                            int controller = card.Controller;
                            var position = card.Position;
                            int slot = card.Slot;
                            if (opponentEnd)
                                foreach (var control in c.State.Effects.Where(e => e.Kind == EffectRecordKind.ReturnControl
                                             && e.Target.Equals(card.Ref) && e.ExpiresTurn <= expires))
                                    controller = control.Player;
                            if (banish && (!c.IsAffected(card) || !c.TryMove(card, DuelZone.Banished))) continue;
                            c.AddEffect(new DuelEffectRecord
                            {
                                Kind = banish ? EffectRecordKind.DelayedReturn : EffectRecordKind.EndReturnToHand,
                                Target = card.Ref, Player = controller, ExpiresTurn = expires, ExpiresPhase = DuelPhase.End,
                                ReturnPosition = position, ReturnSlot = slot
                            });
                        }
                        return true;
                    }};
                }
                case "StoreSelection":
                case "SwapSelection":
                {
                    // 只保存实例和世代；第二次决策覆盖 Selected 时，第一张对象仍可由交换动作取出。
                    bool swap = node.Op == "SwapSelection";
                    return new AtomStep { Execute = (c, link) =>
                    {
                        int id = link.Values["atom.selected"];
                        int generation = id == 0 ? 0 : link.Values["atom.generation"];
                        if (swap)
                        {
                            link.Values["atom.selected"] = link.Values["atom.stored"];
                            link.Values["atom.generation"] = link.Values["atom.storedGeneration"];
                        }
                        link.Values["atom.stored"] = id;
                        link.Values["atom.storedGeneration"] = generation;
                        return true;
                    }};
                }
                case "SelectDistinct":
                {
                    var select = CompileSelector(node.Subject, node.Filter);
                    string prompt = node.Prompt;
                    return new AtomStep { Execute = (c, link) =>
                    {
                        if (!link.Values.Remove(ChoicePending))
                        {
                            var candidates = select(c).Where(card => card.InstanceId != link.Values["atom.stored"]).ToArray();
                            link.Values["atom.selected"] = 0;
                            if (candidates.Length == 0) return true;
                            link.Values[ChoicePending] = 1;
                            c.SelectCards(link, candidates, prompt);
                            return false;
                        }
                        var selected = c.Card(link.Selected[0]);
                        link.Values["atom.selected"] = selected.InstanceId;
                        link.Values["atom.generation"] = selected.Generation;
                        return true;
                    }};
                }
                case "OptionalSendMatching": return CompileMatchingMill(node);
                case "MillThenOptional": return CompileExtraMill(node);
                default: throw new FormatException("结算步骤或参数无效 " + node.Op);
            }
        }

        // 先按指定条件选择第一张，再按该卡实际到达的区域和卡片种类开放第二次可选选择。
        static AtomStep CompileExtraMill(AtomNode node)
        {
            var select = CompileSelector(node.Subject, node.Filter);
            // 送墓后、下一次状态刷新前，CurrentNormal 可能仍为移区前的值。
            Func<EffectContext, DuelCardState, bool> firstMatches = node.ValueFrom == "TreatedAsNormal"
                ? (c, x) => c.Catalog.Get(x.DefinitionId).IsNormal ||
                    c.Engine.HasEffect(EffectRecordKind.TreatAsNormal, c.Player, x)
                : CompileFilter(node.ValueFrom);
            string prompt = node.Prompt;
            return new AtomStep
            {
                Categories = EffectCategories.SendDeckToGraveyard,
                CanActivate = c => select(c).Any(),
                Execute = (c, link) =>
                {
                    if (!link.Values.TryGetValue(ChoicePending, out int step))
                    {
                        var choices = select(c).ToArray();
                        if (choices.Length == 0) return true;
                        link.Values[ChoicePending] = 1;
                        c.SelectCards(link, choices, prompt);
                        return false;
                    }
                    if (step == 1)
                    {
                        var card = c.Card(link.Selected[0]);
                        c.Move(card, DuelZone.Graveyard);
                        var remaining = select(c).ToArray();
                        if (card.Zone == DuelZone.Graveyard && firstMatches(c, card) && remaining.Length > 0)
                        {
                            link.Values[ChoicePending] = 2;
                            c.SelectCards(link, remaining, "可以再送一张卡去墓地", 0, 1);
                            return false;
                        }
                    }
                    else foreach (int id in link.Selected) c.Move(c.Card(id), DuelZone.Graveyard);
                    link.Values.Remove(ChoicePending);
                    c.ShuffleDeck();
                    return true;
                }
            };
        }

        static AtomStep CompileMatchingMill(AtomNode node)
        {
            var select = CompileSelector(node.Subject, node.Filter);
            string prompt = node.Prompt;
            return new AtomStep
            {
                Categories = EffectCategories.SendDeckToGraveyard,
                Execute = (c, link) =>
                {
                    if (link.Values["atom.selected"] == 0) return true;
                    var basis = c.Catalog.Get(c.Card(link.Values["atom.selected"]).DefinitionId);
                    var candidates = select(c).Where(card =>
                    {
                        var other = c.Catalog.Get(card.DefinitionId);
                        return other.Attribute == basis.Attribute && other.Level != basis.Level;
                    }).ToArray();
                    if (!link.Values.TryGetValue(ChoicePending, out int step))
                    {
                        if (candidates.Length == 0) return true;
                        link.Values[ChoicePending] = 1;
                        c.OpenDecision(link, DecisionKind.ChooseMode, new[]
                        {
                            new DecisionOption { Id = "yes", Value = "yes", Label = "从卡组送墓" },
                            new DecisionOption { Id = "no", Value = "no", Label = "不送墓" }
                        }, prompt);
                        return false;
                    }
                    link.Values.Remove(ChoicePending);
                    if (step == 1)
                    {
                        if (link.Answers[0] != "yes") return true;
                        link.Values[ChoicePending] = 2;
                        c.SelectCards(link, candidates, "选择送去墓地的卡");
                        return false;
                    }
                    c.Move(c.Card(link.Selected[0]), DuelZone.Graveyard);
                    c.ShuffleDeck();
                    return true;
                }
            };
        }
    }
}
