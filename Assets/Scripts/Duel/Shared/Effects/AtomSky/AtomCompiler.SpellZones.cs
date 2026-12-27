using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        static AtomStep Excavate(AtomNode node)
        {
            int count = node.Value;
            string prompt = node.Prompt;
            var matches = CompileFilter(node.Filter);
            return new AtomStep
            {
                Categories = EffectCategories.AddFromDeckToHand,
                CanActivate = c => c.State.Players[c.Player].Deck.Count >= count,
                Execute = (c, link) =>
                {
                    if (!link.Values.Remove(ChoicePending))
                    {
                        var cards = c.Deck.Take(count).ToArray();
                        link.Values["excavate-count"] = cards.Length;
                        for (int i = 0; i < cards.Length; i++)
                        {
                            link.Values["excavate." + i] = cards[i].InstanceId;
                            cards[i].RevealedToMask = 3;
                            c.Reveal(cards[i]);
                        }
                        var options = cards.Where(x => matches(c, x)).ToArray();
                        link.Values["atom.excavated"] = options.Length;
                        if (options.Length > 0 && !c.Engine.HasEffect(EffectRecordKind.PreventDeckToHand, c.Player))
                        {
                            link.Values[ChoicePending] = 1;
                            c.SelectCards(link, options, prompt, 0, 1);
                            return false;
                        }
                    }
                    else foreach (int id in link.Selected)
                    {
                        var card = c.Card(id);
                        if (c.TryMove(card, DuelZone.Hand)) c.Reveal(card);
                    }
                    for (int i = 0; i < link.Values["excavate-count"]; i++)
                        c.Card(link.Values["excavate." + i]).RevealedToMask = 0;
                    if (link.Values["excavate-count"] > 0) c.ShuffleDeck();
                    return true;
                }
            };
        }

        static AtomStep SetOrAddToHand(AtomNode node)
        {
            var choices = CompileSelector(node.Subject, node.Filter);
            string prompt = node.Prompt;
            bool CanAdd(EffectContext c) =>
                !c.Engine.HasEffect(EffectRecordKind.PreventDeckToHand, c.Player)
                && c.State.Cards.Any(x => x.Controller != c.Player && MonsterZone(x));
            return new AtomStep
            {
                Categories = EffectCategories.AddFromDeckToHand,
                CanActivate = c => choices(c).Any() && (CanAdd(c)
                    || AvailableSpellSlots(c).Count() > (c.Source.Zone == DuelZone.Hand ? 1 : 0)),
                Execute = (c, link) =>
                {
                    if (!link.Values.TryGetValue(ChoicePending, out int stage))
                    {
                        var cards = choices(c).ToArray();
                        if (cards.Length == 0) return true;
                        link.Values[ChoicePending] = 1;
                        c.SelectCards(link, cards, prompt);
                        return false;
                    }
                    link.Values.Remove(ChoicePending);
                    if (stage == 1)
                    {
                        var selected = c.Card(link.Selected[0]);
                        link.Values["atom.chosen"] = selected.InstanceId;
                        c.Reveal(selected);
                        var modes = new List<DecisionOption>();
                        if (AvailableSpellSlots(c).Any()) modes.Add(new DecisionOption { Id = "set", Value = "set", Label = "盖放" });
                        if (CanAdd(c)) modes.Add(new DecisionOption { Id = "hand", Value = "hand", Label = "加入手卡" });
                        if (modes.Count == 0) return true;
                        link.Values[ChoicePending] = 2;
                        c.OpenDecision(link, DecisionKind.ChooseMode, modes, "选择盖放或加入手卡");
                        return false;
                    }
                    var card = c.Card(link.Values["atom.chosen"]);
                    if (stage == 2)
                    {
                        if (link.Answers[0] == "hand")
                        {
                            c.Move(card, DuelZone.Hand);
                            c.Reveal(card);
                            c.ShuffleDeck();
                            return true;
                        }
                        link.Values[ChoicePending] = 3;
                        OpenSetZones(c, link, AvailableSpellSlots(c));
                        return false;
                    }
                    if (c.Engine.TryMove(card, DuelZone.SpellTrap, c.Player, int.Parse(link.Answers[0], CultureInfo.InvariantCulture),
                        CardPosition.FaceDown, MoveCause.Effect, c.SourceRef, c.Player))
                    {
                        card.SetTurn = c.State.Turn;
                        c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.CannotActivateCard,
                            Target = card.Ref, Player = c.Player, ExpiresTurn = c.State.Turn });
                    }
                    c.ShuffleDeck();
                    return true;
                }
            };
        }

        static void OpenSetZones(EffectContext c, DuelChainLink link, IEnumerable<int> slots) =>
            c.OpenDecision(link, DecisionKind.ChooseZone, slots.Select(slot => new DecisionOption
            {
                DestinationZone = slot == 5 ? DuelZone.Field : DuelZone.SpellTrap,
                Id = slot.ToString(CultureInfo.InvariantCulture), Value = slot.ToString(CultureInfo.InvariantCulture),
                Label = slot == 5 ? "场地区域" : "魔法陷阱区域 " + (slot + 1)
            }), "选择盖放区域");

        static AtomStep SetFromGrave(AtomNode node)
        {
            var select = CompileSelector(node.Subject, node.Filter);
            string prompt = node.Prompt;
            int set = node.Value;
            int Count(EffectContext c) => c.State.TurnFacts.Count(f => f.Kind == DuelEventKind.Activated
                && f.Player == c.Player && f.IsCardActivation && f.ActivationKind == RuleCardKind.Spell
                && c.Catalog.Get(f.DefinitionId).BelongsTo(set)
                && f.PresentCards.Any(card => card.Ref.Equals(c.SourceRef) && card.Zone == DuelZone.SpellTrap
                    && card.Position != CardPosition.FaceDown)
                && !c.State.TurnFacts.Any(result => result.ChainId == f.ChainId
                    && result.LinkNumber == f.LinkNumber && result.ActivationNegated));
            bool IsField(EffectContext c, DuelCardState card) => c.Catalog.Get(card.DefinitionId).SpellTrapType == RuleSpellTrapType.Field;
            IEnumerable<DuelCardState> Choices(EffectContext c) => select(c).Where(card => IsField(c, card) || AvailableSpellSlots(c).Any());
            return new AtomStep
            {
                CanActivate = c => Count(c) > 0 && Choices(c).Any(),
                Execute = (c, link) =>
                {
                    if (!link.Values.TryGetValue(ChoicePending, out int index))
                    {
                        var cards = Choices(c).ToArray();
                        int names = cards.Select(card => c.Catalog.Get(card.DefinitionId).OriginalNameId).Distinct().Count();
                        int max = Math.Min(Count(c), Math.Min(names, AvailableSpellSlots(c).Count() + 1));
                        if (max == 0) return true;
                        link.Values[ChoicePending] = -1;
                        c.SelectCards(link, cards, prompt, 1, max);
                        c.State.PendingDecision.UniqueOriginalNames = true;
                        c.State.PendingDecision.RequireSetCapacity = true;
                        return false;
                    }
                    if (index == -1)
                    {
                        link.Values["set-count"] = link.Selected.Count;
                        for (int i = 0; i < link.Selected.Count; i++)
                        {
                            link.Values["set-card." + i] = link.Selected[i];
                            c.Reveal(c.Card(link.Selected[i]));
                        }
                    }
                    else link.Values["set-zone." + index] = int.Parse(link.Answers[0], CultureInfo.InvariantCulture);
                    link.Values[ChoicePending] = ++index;
                    if (index < link.Values["set-count"])
                    {
                        var card = c.Card(link.Values["set-card." + index]);
                        var reserved = Enumerable.Range(0, index).Select(i => link.Values["set-zone." + i]).ToArray();
                        OpenSetZones(c, link, IsField(c, card) ? new[] { 5 } : AvailableSpellSlots(c).Except(reserved));
                        return false;
                    }
                    // 全部场位选定后才开始移区，公开的选择和非公开的盖放位置不建立可观察的映射。
                    for (int i = 0; i < index; i++)
                    {
                        var card = c.Card(link.Values["set-card." + i]);
                        int slot = link.Values["set-zone." + i];
                        if (slot == 5)
                            foreach (var previous in c.State.Cards.Where(x => x.Controller == c.Player && x.Zone == DuelZone.Field).ToArray())
                                c.Engine.Move(previous, DuelZone.Graveyard, previous.Owner, cause: MoveCause.Rule);
                        c.Engine.Move(card, slot == 5 ? DuelZone.Field : DuelZone.SpellTrap, c.Player,
                            slot == 5 ? 0 : slot, CardPosition.FaceDown, MoveCause.Effect, link.Source, c.Player);
                        card.SetTurn = c.State.Turn;
                        var moved = c.State.PendingFacts.Last(f => f.Kind == DuelEventKind.Moved && f.Card.Equals(card.Ref));
                        moved.VisibleToMask = 1 << c.Player;
                        c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.BanishWhenLeavesField, Target = card.Ref });
                    }
                    link.Values.Remove(ChoicePending);
                    return true;
                }
            };
        }
    }
}
