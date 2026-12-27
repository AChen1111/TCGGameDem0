using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        static bool CanReturnToDeck(EffectContext c, DuelCardState card) =>
            !c.Catalog.Get(card.DefinitionId).IsExtra || !c.Engine.HasEffect(EffectRecordKind.CannotReturnToExtra, card.Controller, card);

        // 一张指定的单卡或各选一张组成对子。候选组合同时传给 DuelEngine 校验回答。
        static AtomStep CompileReturnGroup(AtomNode node)
        {
            var source = CompileSelector(node.Subject, "");
            var single = CompileFilter(node.Filter);
            var pair = node.ValueFrom.Split(';').Select(CompileFilter).ToArray();
            if (pair.Length != 2 || node.Filter.Length == 0)
                throw new FormatException("回收组需要单张筛选条件和一对组合条件");
            IEnumerable<List<DuelCardState>> Groups(EffectContext c)
            {
                var cards = source(c).ToArray();
                foreach (var card in cards.Where(x => single(c, x))) yield return new List<DuelCardState> { card };
                foreach (var first in cards.Where(x => pair[0](c, x)))
                foreach (var second in cards.Where(x => first != x && pair[1](c, x)))
                    yield return new List<DuelCardState> { first, second };
            }
            string prompt = node.Prompt;
            return new AtomStep
            {
                Categories = EffectCategories.AddFromGraveyardToHandDeckExtra,
                CanActivate = c => Groups(c).Any(),
                Execute = (c, link) =>
                {
                    if (!link.Values.Remove("atom.returnGroup.pending"))
                    {
                        link.Values[MoveSucceeded] = 0;
                        var groups = Groups(c).ToArray();
                        if (groups.Length == 0) return true;
                        c.SelectCards(link, groups.SelectMany(xs => xs).Distinct(), prompt,
                            groups.Min(xs => xs.Count), groups.Max(xs => xs.Count));
                        c.State.PendingDecision.AllowedCardGroups = groups.Select(xs => xs.Select(x => x.Ref).ToList()).ToList();
                        link.Values["atom.returnGroup.pending"] = 1;
                        return false;
                    }
                    bool returned = true;
                    foreach (int id in link.Selected)
                    {
                        var x = c.Card(id);
                        c.Move(x, DuelZone.Deck, CardPosition.FaceDown);
                        returned &= x.Zone == (c.Catalog.Get(x.DefinitionId).IsExtra ? DuelZone.ExtraDeck : DuelZone.Deck);
                    }
                    link.Values[MoveSucceeded] = returned ? link.Selected.Count : 0;
                    c.ShuffleDeck();
                    return true;
                }
            };
        }

        static AtomStep CompileReturnForExchange(AtomNode node)
        {
            var matches = CompileFilter(node.Filter);
            var field = CompileSelector(node.Subject, node.Filter);
            string prompt = node.Prompt;
            IEnumerable<DuelCardState> Candidates(EffectContext c) => field(c).Where(x => c.IsAffected(x)
                && CanReturnToDeck(c, x) && c.Deck.Any(other => matches(c, other)
                    && c.Catalog.Get(other.DefinitionId).OriginalNameId != x.CurrentNameId
                    && c.Engine.CanSpecialSummonConditions(other, c.Player)
                    && (x.Zone == DuelZone.Monster || c.Engine.GetSpecialSummonDestinations(other, c.Player).Any())));
            return new AtomStep { CanActivate = c => Candidates(c).Any(), Execute = (c, link) =>
            {
                if (!link.Values.Remove("atom.exchange.pending"))
                {
                    link.Values[MoveSucceeded] = 0;
                    var choices = Candidates(c).ToArray();
                    if (choices.Length == 0) return true;
                    link.Values["atom.exchange.pending"] = 1;
                    c.SelectCards(link, choices, prompt);
                    return false;
                }
                var x = c.Card(link.Selected[0]);
                link.StringValues["atom.returned.name"] = x.CurrentNameId;
                c.Move(x, DuelZone.Deck, CardPosition.FaceDown);
                if (!DuelEngine.OnField(x))
                {
                    link.Values[MoveSucceeded] = 1;
                    c.ShuffleDeck();
                }
                return true;
            }};
        }

        static AtomStep CompileSummonDifferent(AtomNode node)
        {
            var select = CompileSelector(node.Subject, node.Filter);
            string prompt = node.Prompt;
            return new AtomStep { Categories = EffectCategories.SpecialSummonFromDeck, Execute = (c, link) =>
            {
                const string pending = "atom.exchange.id";
                if (!link.Values.ContainsKey(pending))
                {
                    var choices = select(c).Where(x => c.Catalog.Get(x.DefinitionId).OriginalNameId != link.StringValues["atom.returned.name"]
                        && c.CanSpecialSummon(x, c.Player)).ToArray();
                    if (choices.Length == 0) return true;
                    link.Values[pending] = 0;
                    c.SelectCards(link, choices, prompt);
                    return false;
                }
                if (link.Values[pending] == 0) link.Values[pending] = link.Selected[0];
                if (!ResumeFlow(c, link, step => EffectSummonFlow.Resume(c, step, c.Card(link.Values[pending]), 0))) return false;
                c.ShuffleDeck();
                link.Values.Remove(pending);
                return true;
            }};
        }

        // 素材验算复用召唤配方。下一个步骤按玩家选择的顺序放在牌库底部。
        static AtomStep CompileFusionReturn(AtomNode n)
        {
            int maximum = n.Value;
            var required = CompileFilter(n.Filter);
            string prompt = n.Prompt;
            IEnumerable<DuelCardState> Materials(EffectContext c) => c.State.Cards.Where(x =>
                c.Catalog.Get(x.DefinitionId).Kind == RuleCardKind.Monster && CanReturnToDeck(c, x)
                && (x.Controller == c.Player && MonsterZone(x)
                    || x.Owner == c.Player && (x.Zone == DuelZone.Hand || x.Zone == DuelZone.Graveyard
                        || x.Zone == DuelZone.Banished && x.Position != CardPosition.FaceDown)));
            DuelCardState[][] Groups(EffectContext c, DuelCardState target) =>
                c.Engine.GetFusionMaterialGroups(target, c.Player, Materials(c), maximum)
                    .Where(group => group.Any(x => required(c, x))).ToArray();
            IEnumerable<DuelCardState> Targets(EffectContext c) => Owned(c, c.Player, DuelZone.ExtraDeck)
                .Where(x => c.Catalog.Get(x.DefinitionId).MonsterType == RuleMonsterType.Fusion
                    && c.Engine.CanSpecialSummonConditions(x, c.Player, ignore: true) && Groups(c, x).Length > 0);
            return new AtomStep { Categories = EffectCategories.AddFromGraveyardToHandDeckExtra,
                CanActivate = c => Targets(c).Any(), Execute = (c, link) =>
            {
                const string key = "atom.bottom.stage";
                link.Values.TryGetValue(key, out int phase);
                if (phase == 0)
                {
                    link.Values[MoveSucceeded] = 0;
                    var choices = Targets(c).ToArray();
                    if (choices.Length == 0) return true;
                    link.Values[key] = 1;
                    c.SelectCards(link, choices, prompt);
                    return false;
                }
                if (phase == 1)
                {
                    var card = c.Card(link.Selected[0]);
                    link.Values["atom.bottom.target"] = card.InstanceId;
                    var groups = Groups(c, card);
                    c.SelectCards(link, groups.SelectMany(xs => xs).Distinct(), "选择回到卡组的素材",
                        groups.Min(g => g.Length), groups.Max(g => g.Length));
                    c.State.PendingDecision.MaterialRecipeId = card.DefinitionId;
                    c.State.PendingDecision.AllowedCardGroups = groups.Select(g => g.Select(x => x.Ref).ToList()).ToList();
                    link.Values[key] = 2;
                    return false;
                }
                if (phase == 2)
                {
                    link.Values[key] = 3;
                    c.OpenDecision(link, DecisionKind.OrderCards, link.Selected.Select(id => new DecisionOption
                        { Id = id.ToString(CultureInfo.InvariantCulture), HasCard = true, Card = c.Card(id).Ref,
                            Label = c.Catalog.Get(c.Card(id).DefinitionId).Name }),
                        "选择卡组底的素材顺序", link.Selected.Count, link.Selected.Count);
                    return false;
                }
                bool all = true;
                link.Values["atom.bottom.count"] = link.Selected.Count;
                for (int i = 0; i < link.Selected.Count; i++)
                {
                    var x = c.Card(link.Selected[i]);
                    var printed = c.Catalog.Get(x.DefinitionId);
                    c.Move(x, DuelZone.Deck, CardPosition.FaceDown);
                    all &= x.Zone == (printed.IsExtra ? DuelZone.ExtraDeck : DuelZone.Deck);
                    link.StringValues["atom.bottom.name." + i] = x.Zone == DuelZone.Deck ? printed.OriginalNameId : "";
                }
                link.Values[MoveSucceeded] = all ? 1 : 0;
                link.Values.Remove(key);
                return true;
            }};
        }

        static AtomStep CompileSummonPrepared(AtomNode n)
        {
            string name = n.Filter;
            if (name.Length != 0 && (name.Length != 8 || !name.All(char.IsDigit)))
                throw new FormatException("额外卡组回收保护需要指定原本卡名编号");
            return new AtomStep { Execute = (c, link) =>
            {
                var target = c.Card(link.Values["atom.bottom.target"]);
                if (!ResumeFlow(c, link, step => EffectSummonFlow.Resume(c, step, target, 0, ignore: true))) return false;
                if (name.Length > 0 && MonsterZone(target) && Enumerable.Range(0, link.Values["atom.bottom.count"])
                    .Any(i => link.StringValues["atom.bottom.name." + i] == name))
                    c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.CannotReturnToExtra, Target = target.Ref });
                return true;
            }};
        }
    }
}
