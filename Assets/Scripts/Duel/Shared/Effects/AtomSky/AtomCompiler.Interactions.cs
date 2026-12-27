using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        static readonly string[] SkyOperations =
        {
            "ActivatePersistent", "CannotSummonName", "CannotActivateName", "OnlyExtraDeckRace", "SpellResponsesBlocked",
            "SendSourceIfCountAtMost", "ReturnSourceControl", "EquipToSource", "SummonSourceToOpponent",
            "BonusByAttributes", "RecoverOrSummon", "ReturnFromHand", "DrawAndCheckAttribute",
            "Excavate", "SetOrAddToHand", "SetDistinctFromGrave", "SendWhenExcavated",
            "RecycleAndBounce", "LinkByEffect", "SummonPair", "RewriteChainToDestroy"
        };

        static AtomStep CompileSkyAction(AtomNode node)
        {
            int value = node.Value;
            switch (node.Op)
            {
                case "ActivatePersistent": return new AtomStep
                {
                    CanActivate = c => c.Source.Zone == DuelZone.Hand || c.Source.Position == CardPosition.FaceDown,
                    Execute = (c, link) => true
                };
                case "CannotSummonName":
                case "CannotActivateName":
                {
                    var kind = Named<EffectRecordKind>(node.Op);
                    return new AtomStep { Execute = (c, link) =>
                    {
                        c.AddEffect(new DuelEffectRecord { Kind = kind, NameId = link.StringValues["declared-name"],
                            ExpiresTurn = c.State.Turn });
                        return true;
                    }};
                }
                case "OnlyExtraDeckRace" when value > 0:
                case "SpellResponsesBlocked":
                {
                    var kind = Named<EffectRecordKind>(node.Op);
                    bool self = IsSelf(node);
                    return new AtomStep { Execute = (c, link) =>
                    {
                        c.AddEffect(new DuelEffectRecord { Kind = kind, Player = self ? c.Player : 1 - c.Player,
                            Value = value, ExpiresTurn = c.State.Turn });
                        return true;
                    }};
                }
                case "SendSourceIfCountAtMost" when value >= 0:
                {
                    var select = CompileSelector(node.Subject, node.Filter);
                    return new AtomStep { Execute = (c, link) =>
                    {
                        if (c.Source.Ref.Equals(link.Source) && DuelEngine.OnField(c.Source) && select(c).Count() <= value)
                            c.Move(c.Source, DuelZone.Graveyard);
                        return true;
                    }};
                }
                case "ReturnSourceControl": return new AtomStep { Execute = (c, link) =>
                {
                    if (c.Source.Zone == DuelZone.Monster && c.Source.Controller != c.Player)
                        c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.ReturnControl, Target = c.Source.Ref,
                            Player = c.Source.Owner, ExpiresTurn = c.State.Turn });
                    return true;
                }};
                case "SummonSourceToOpponent": return new AtomStep
                {
                    Categories = EffectCategories.SpecialSummonFromGraveyard,
                    CanActivate = c => c.CanSpecialSummon(c.Source, 1 - c.Player),
                    Execute = (c, link) =>
                    {
                        if (!ResumeFlow(c, link, sub => EffectSummonFlow.Resume(c, sub, c.Source, 0, controller: 1 - c.Player)))
                            return false;
                        link.Values[MoveSucceeded] = c.Source.Zone == DuelZone.Monster && c.Source.Controller != c.Player ? 1 : 0;
                        return true;
                    }
                };
                case "EquipToSource" when node.Subject == "Target": return CompileEquipment(node);
                case "BonusByAttributes" when value > 0:
                {
                    var filter = CompileFilter(node.Filter);
                    var attributes = node.ValueFrom.Split(';').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    return new AtomStep { Execute = (c, link) =>
                    {
                        var matches = c.State.Cards.Where(card => card.Controller == c.Player
                            && (DuelEngine.OnField(card) || card.Zone == DuelZone.Graveyard) && filter(c, card))
                            .Select(card => card.CurrentAttribute).ToArray();
                        if (link.Values["atom.selected"] != 0 && attributes.All(matches.Contains))
                        {
                            var summoned = c.Card(link.Values["atom.selected"]);
                            if (summoned.Zone == DuelZone.ExtraMonster)
                                c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.AddAttack, Target = summoned.Ref, Value = value });
                        }
                        return true;
                    }};
                }
                case "RecoverOrSummon" when node.Subject == "Selected": return RecoverOrSummon(node);
                case "DrawAndCheckAttribute" when node.Subject == "OwnGraveyard": return DrawAndCheckAttribute(node);
                case "ReturnFromHand" when node.Subject == "OpponentHand": return ReturnFromHand(node);
                case "Excavate" when node.Subject == "OwnDeck" && value > 0: return Excavate(node);
                case "SetOrAddToHand" when node.Subject == "OwnDeck": return SetOrAddToHand(node);
                case "SetDistinctFromGrave" when node.Subject == "OwnGraveyard" && value > 0: return SetFromGrave(node);
                case "RecycleAndBounce" when node.Subject == "Target" && value > 0: return RecycleAndBounce(node);
                case "LinkByEffect" when node.Subject == "OwnExtraDeck": return LinkByEffect(node);
                case "SummonPair" when node.Subject == "OwnDeckOrGraveyard" && node.Filter.Length > 0 && node.ValueFrom.Length > 0:
                    return SummonPair(node);
                case "RewriteChainToDestroy": return RewriteChainToDestroy(node);
                case "SendWhenExcavated" when node.Subject == "Target":
                {
                    var send = CompileAction(new AtomNode { Op = "SendToGrave", Subject = "Target", Filter = "OnField" });
                    return new AtomStep { Execute = (c, link) => link.Values["atom.excavated"] == 0 || send.Execute(c, link) };
                }
                default: throw new FormatException("无效的场面结算节点 " + node.Op);
            }
        }

        static AtomStep RewriteChainToDestroy(AtomNode node)
        {
            string subject = node.Subject, filter = node.Filter, prompt = node.Prompt;
            CompileSelector(subject, filter);
            return new AtomStep { Execute = (c, link) =>
            {
                var previous = c.State.Chain.Single(x => x.Number == link.Values["responded-link"]);
                previous.ReplacementCardId = c.Source.DefinitionId;
                previous.ReplacementProgram = "atom.destroy";
                previous.Step = 0;
                previous.Selected.Clear();
                previous.Answers.Clear();
                previous.Targets.Clear();
                previous.Categories = EffectCategories.None;
                previous.StringValues["rewrite.subject"] = subject;
                previous.StringValues["rewrite.filter"] = filter;
                previous.StringValues["rewrite.prompt"] = prompt;
                return true;
            }};
        }

        // 改写后仍由原链节的控制者选择对象；响应方只提供选择条件。
        internal static void ResolveDestroyReplacement(EffectContext c, DuelChainLink link)
        {
            if (link.Step == 0)
            {
                var cards = CompileSelector(link.StringValues["rewrite.subject"], link.StringValues["rewrite.filter"])(c).ToArray();
                if (cards.Length == 0) { link.Step = 2; return; }
                link.Step = 1;
                c.SelectCards(link, cards, link.StringValues["rewrite.prompt"]);
                return;
            }
            if (link.Step == 1 && c.DestroyMany(link, new[] { c.Card(link.Selected[0]) }).Completed) link.Step = 2;
        }

        static AtomStep DrawAndCheckAttribute(AtomNode node)
        {
            var select = CompileSelector(node.Subject, node.Filter);
            string prompt = node.Prompt;
            return new AtomStep
            {
                Categories = EffectCategories.AddFromDeckToHand,
                CanActivate = c => c.State.Players[c.Player].Deck.Count > 0 && !c.Engine.HasEffect(EffectRecordKind.PreventDeckToHand, c.Player)
                    && select(c).Any(),
                Execute = (c, link) =>
                {
                    if (link.Values.Remove(ChoicePending))
                    {
                        c.Move(c.Card(link.Selected[0]), DuelZone.Graveyard);
                        return true;
                    }
                    if (c.Engine.HasEffect(EffectRecordKind.PreventDeckToHand, c.Player)) return true;
                    if (c.State.Players[c.Player].Deck.Count == 0) { c.Engine.Draw(c.Player, 1); return true; }
                    var drawn = c.Card(c.State.Players[c.Player].Deck[0]);
                    c.Engine.Draw(c.Player, 1);
                    c.Reveal(drawn);
                    if (c.Catalog.Get(drawn.DefinitionId).Kind != RuleCardKind.Monster) return true;
                    if (!select(c).Any(x => (x.CurrentAttribute & drawn.CurrentAttribute) != 0))
                    { c.Engine.Draw(c.Player, 1); return true; }
                    link.Values[ChoicePending] = 1;
                    c.SelectCards(link, Owned(c, c.Player, DuelZone.Hand), prompt);
                    return false;
                }
            };
        }

        static AtomStep ReturnFromHand(AtomNode node)
        {
            var select = CompileSelector(node.Subject, node.Filter);
            string prompt = node.Prompt;
            return new AtomStep
            {
                CanActivate = c => select(c).Any(),
                Execute = (c, link) =>
                {
                    if (!link.Values.Remove(ChoicePending))
                    {
                        var cards = select(c).ToArray();
                        if (cards.Length == 0) return true;
                        foreach (var card in cards)
                        {
                            link.Values["peek." + card.InstanceId] = card.RevealedToMask;
                            card.RevealedToMask |= 1 << c.Player;
                            c.Reveal(card);
                        }
                        link.Values[ChoicePending] = 1;
                        c.SelectCards(link, cards, prompt);
                        return false;
                    }
                    c.Move(c.Card(link.Selected[0]), DuelZone.Deck, CardPosition.FaceDown);
                    c.Engine.Shuffle(c.State.Players[1 - c.Player].Deck);
                    c.Engine.Emit(DuelEventKind.Shuffled, 1 - c.Player);
                    foreach (var card in select(c)) card.RevealedToMask = link.Values["peek." + card.InstanceId];
                    return true;
                }
            };
        }

        static IEnumerable<int> AvailableSpellSlots(EffectContext c) =>
            Enumerable.Range(0, 5).Where(slot => c.Engine.FreeSpellSlot(c.Player, slot));

        static AtomStep CompileEquipment(AtomNode node)
        {
            var select = ResolveTargets(node);
            return new AtomStep
            {
                CanActivate = c => AvailableSpellSlots(c).Any(),
                Execute = (c, link) =>
                {
                    var target = select(c, link).SingleOrDefault();
                    if (target == null || !c.Source.Ref.Equals(link.Source) || !DuelEngine.OnField(c.Source) || !c.IsAffected(target))
                        return true;
                    if (!link.Values.Remove(ChoicePending))
                    {
                        var slots = AvailableSpellSlots(c).ToArray();
                        if (slots.Length == 0) return true;
                        link.Values[ChoicePending] = 1;
                        c.OpenDecision(link, DecisionKind.ChooseZone, slots.Select(slot => new DecisionOption
                        {
                            DestinationZone = DuelZone.SpellTrap, Id = slot.ToString(CultureInfo.InvariantCulture),
                            Value = slot.ToString(CultureInfo.InvariantCulture), Label = "装备区域 " + slot
                        }), "选择装备区域");
                        return false;
                    }
                    if (c.Engine.TryMove(target, DuelZone.SpellTrap, c.Player, int.Parse(link.Answers[0], CultureInfo.InvariantCulture),
                        CardPosition.FaceUp, MoveCause.Effect, link.Source, c.Player)) target.EquipTarget = link.Source;
                    return true;
                }
            };
        }

        static AtomStep RecoverOrSummon(AtomNode node)
        {
            string prompt = node.Prompt;
            return new AtomStep
            {
                Categories = EffectCategories.AddFromGraveyardToHandDeckExtra | EffectCategories.SpecialSummonFromGraveyard,
                Execute = (c, link) =>
                {
                    if (link.Values["atom.selected"] == 0) return true;
                    var selected = c.Card(link.Values["atom.selected"]);
                    if (!link.Values.TryGetValue(ChoicePending, out int step))
                    {
                        if (!c.CanSpecialSummon(selected, c.Player))
                        {
                            if (c.TryMove(selected, DuelZone.Hand)) c.Reveal(selected);
                            return true;
                        }
                        link.Values[ChoicePending] = 1;
                        c.OpenDecision(link, DecisionKind.ChooseMode, new[]
                        {
                            new DecisionOption { Id = "hand", Value = "hand", Label = "加入手卡" },
                            new DecisionOption { Id = "summon", Value = "summon", Label = "特殊召唤" }
                        }, prompt);
                        return false;
                    }
                    if (step == 1 && link.Answers[0] == "hand")
                    {
                        link.Values.Remove(ChoicePending);
                        if (c.TryMove(selected, DuelZone.Hand)) c.Reveal(selected);
                        return true;
                    }
                    link.Values[ChoicePending] = 2;
                    if (!ResumeFlow(c, link, cursor => EffectSummonFlow.Resume(c, cursor, selected, 0))) return false;
                    link.Values.Remove(ChoicePending);
                    return true;
                }
            };
        }
    }
}
