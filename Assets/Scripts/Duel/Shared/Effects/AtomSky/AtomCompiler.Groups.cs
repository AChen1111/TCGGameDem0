using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        // 两个筛选器组成等量选择组。Subject/Filter 指定第一组，ValueFrom 为第二组的“区域:筛选”，Value 指定最多配对数。
        sealed class PairTargets : IActivationCost
        {
            readonly Func<EffectContext, IEnumerable<DuelCardState>> m_first, m_second;
            public int MinCosts => 2;
            public int MaxCosts { get; }
            public int DeckCardsConsumed => 0;
            public PairTargets(AtomNode node)
            {
                var second = node.ValueFrom.Split(':');
                if (second.Length != 2 || node.Value < 1 || node.Value > 60)
                    throw new FormatException("成对选择需要第二组区域、筛选及可选对数");
                m_first = CompileSelector(node.Subject, node.Filter);
                m_second = CompileSelector(second[0], second[1]);
                MaxCosts = node.Value * 2;
            }

            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) =>
                m_first(c).Concat(m_second(c)).Where(c.CanTarget).Distinct();
            public bool CanPay(EffectContext c) => m_first(c).Any(c.CanTarget) && m_second(c).Any(c.CanTarget)
                && CostCandidates(c).Skip(1).Any();
            public string Validate(EffectContext c, DuelCommand command)
            {
                var ids = command.Cards;
                if (ids.Length < 2 || ids.Length > MaxCosts || ids.Length % 2 != 0 || ids.Distinct().Count() != ids.Length)
                    return "INVALID_TARGET_GROUP";
                var a = m_first(c).Where(c.CanTarget).Select(x => x.InstanceId).ToArray();
                var b = m_second(c).Where(c.CanTarget).Select(x => x.InstanceId).ToArray();
                // 两组可能相交，例如“己方一只”和“场上另一只”。每张最多占一组，保证存在等分方案。
                return ids.All(id => a.Contains(id) || b.Contains(id))
                    && ids.Count(a.Contains) >= ids.Length / 2 && ids.Count(b.Contains) >= ids.Length / 2
                    ? "" : "INVALID_TARGET_GROUP";
            }
            public void Pay(EffectContext c, DuelCommand command, DuelChainLink link) =>
                link.Targets.AddRange(command.Cards.Select(id => c.Card(id).Ref));
        }

        static AtomStep RecycleAndBounce(AtomNode node)
        {
            int per = node.Value;
            string prompt = node.Prompt;
            return new AtomStep
            {
                Categories = EffectCategories.AddFromGraveyardToHandDeckExtra,
                Execute = (c, link) =>
                {
                    if (link.Values.Remove(ChoicePending))
                    {
                        foreach (int id in link.Selected)
                        {
                            var card = c.Card(id);
                            if (c.IsAffected(card)) c.TryMove(card, DuelZone.Hand);
                        }
                        return true;
                    }
                    var targets = c.State.Cards.Where(x => link.Targets.Contains(x.Ref) && x.Zone == DuelZone.Graveyard).ToArray();
                    int returned = targets.Count(x => c.IsAffected(x) && c.TryMove(x, DuelZone.Deck));
                    c.ShuffleDeck();
                    var field = c.State.Cards.Where(DuelEngine.OnField).ToArray();
                    if (returned < per || field.Length == 0) return true;
                    link.Values[ChoicePending] = 1;
                    c.OpenDecision(link, DecisionKind.ChooseCards, field.Select(x => new DecisionOption
                    {
                        Id = x.InstanceId.ToString(CultureInfo.InvariantCulture), HasCard = true, Card = x.Ref,
                        Label = c.Catalog.Get(x.DefinitionId).Name
                    }), prompt, 0, Math.Min(returned / per, field.Length));
                    return false;
                }
            };
        }

        static AtomStep LinkByEffect(AtomNode node)
        {
            string prompt = node.Prompt;
            var select = CompileSelector(node.Subject, node.Filter);
            IEnumerable<DuelCardState> Choices(EffectContext c) =>
                select(c).Where(card => c.Engine.GetExtraSummonMaterialGroups(card, c.Player).Count > 0);
            return new AtomStep
            {
                CanActivate = c => Choices(c).Any(),
                Execute = (c, link) =>
                {
                    if (!link.Values.TryGetValue(ChoicePending, out int phase))
                    {
                        var targets = Choices(c).ToArray();
                        if (targets.Length == 0) return true;
                        link.Values[ChoicePending] = 1;
                        c.SelectCards(link, targets, prompt);
                        return false;
                    }
                    if (phase == 1)
                    {
                        var target = c.Card(link.Selected[0]);
                        link.Values["atom.extra"] = target.InstanceId;
                        var groups = c.Engine.GetExtraSummonMaterialGroups(target, c.Player);
                        link.Values[ChoicePending] = 2;
                        c.SelectCards(link, groups.SelectMany(group => group).Distinct(), "选择连接素材",
                            groups.Min(group => group.Length), groups.Max(group => group.Length));
                        c.State.PendingDecision.AllowedCardGroups = groups.Select(g => g.Select(x => x.Ref).ToList()).ToList();
                        return false;
                    }
                    if (phase == 2)
                    {
                        link.Values["material-count"] = link.Selected.Count;
                        for (int i = 0; i < link.Selected.Count; i++) link.Values["material:" + i] = link.Selected[i];
                        var slots = c.Engine.GetExtraSummonDestinations(c.Card(link.Values["atom.extra"]), c.Player,
                            link.Selected.Select(c.Card).ToArray());
                        link.Values[ChoicePending] = 3;
                        c.OpenDecision(link, DecisionKind.ChooseZone, slots.Select(slot => new DecisionOption
                        {
                            Id = slot.ToString(CultureInfo.InvariantCulture), Value = slot.ToString(CultureInfo.InvariantCulture),
                            Label = "区域 " + (slot + 1)
                        }), "选择连接召唤区域");
                        return false;
                    }
                    link.Values.Remove(ChoicePending);
                    var materials = Enumerable.Range(0, link.Values["material-count"])
                        .Select(i => c.Card(link.Values["material:" + i])).ToArray();
                    c.Engine.ExtraSummonByEffect(c.Card(link.Values["atom.extra"]), materials, c.Player,
                        int.Parse(link.Answers[0], CultureInfo.InvariantCulture), effectSource: link.Source);
                    return true;
                }
            };
        }

        static AtomStep SummonPair(AtomNode node)
        {
            var scope = CompileSelector(node.Subject, "");
            var first = CompileFilter(node.Filter);
            var second = CompileFilter(node.ValueFrom);
            string prompt = node.Prompt;
            IEnumerable<DuelCardState[]> Pairs(EffectContext c)
            {
                var cards = scope(c).Where(x => c.Engine.CanSpecialSummonConditions(x, c.Player)).ToArray();
                foreach (var a in cards.Where(x => first(c, x)))
                foreach (var b in cards.Where(x => second(c, x)))
                    if (a != b && !second(c, a) && !first(c, b)) yield return new[] { a, b };
            }
            return new AtomStep
            {
                Categories = EffectCategories.SpecialSummonFromDeck | EffectCategories.SpecialSummonFromGraveyard,
                CanActivate = c => Pairs(c).Any()
                    && 5 - c.State.Cards.Count(x => x.Controller == c.Player && x.Zone == DuelZone.Monster)
                        + (c.Source.Zone == DuelZone.Monster ? 1 : 0) >= 2
                    && !c.Engine.ApplicableEffects().Any(record => record.Kind == EffectRecordKind.SummonGroupLimit
                        && (record.Player < 0 || record.Player == c.Player) && record.Value < 2),
                Execute = (c, link) =>
                {
                    if (!link.Values.TryGetValue(ChoicePending, out int phase))
                    {
                        var pairs = Pairs(c).Where(group => c.Engine.CanSpecialSummonGroup(group, c.Player)).ToArray();
                        link.Values[MoveSucceeded] = 0;
                        if (pairs.Length == 0) return true;
                        link.Values[ChoicePending] = 1;
                        c.SelectCards(link, pairs.SelectMany(pair => pair).Distinct(), prompt, 2, 2);
                        c.State.PendingDecision.AllowedCardGroups = pairs.Select(group => group.Select(x => x.Ref).ToList()).ToList();
                        return false;
                    }
                    if (phase == 1)
                    {
                        var cards = link.Selected.Select(c.Card).ToArray();
                        link.Values["atom.first"] = cards.Single(x => first(c, x)).InstanceId;
                        link.Values["atom.second"] = cards.Single(x => second(c, x)).InstanceId;
                        link.Values[ChoicePending] = 2;
                    }
                    var a = c.Card(link.Values["atom.first"]);
                    var b = c.Card(link.Values["atom.second"]);
                    if (link.Values[ChoicePending] == 2)
                    {
                        if (!ResumeFlow(c, link, cursor => EffectSummonFlow.Resume(c, cursor, a, 0))) return false;
                        link.Values[ChoicePending] = 3;
                    }
                    if (!ResumeFlow(c, link, cursor => EffectSummonFlow.Resume(c, cursor, b, 0))) return false;
                    link.Values.Remove(ChoicePending);
                    if (a.Zone == DuelZone.Monster && a.Controller == c.Player && b.Zone == DuelZone.Monster && b.Controller == c.Player)
                        link.Values[MoveSucceeded] = 2;
                    return true;
                }
            };
        }
    }
}
