using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        // 取除素材使用发动时的 Cards，结算时可以选中刚作为代价送入墓地的怪兽。
        sealed class DetachCost : IActivationCost
        {
            readonly Func<EffectContext,IEnumerable<DuelCardState>> m_cards;
            public DetachCost(AtomNode n)
            {
                MinCosts = n.Value;
                m_cards = CompileSelector("OwnMaterials", n.Filter);
            }
            public int MinCosts { get; }
            public int MaxCosts => MinCosts;
            public int DeckCardsConsumed => 0;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) => m_cards(c);
            public bool CanPay(EffectContext c) => m_cards(c).Count() >= MinCosts;
            public string Validate(EffectContext c, DuelCommand cmd) => cmd.Cards.Length == MinCosts &&
                cmd.Cards.Distinct().Count() == MinCosts && cmd.Cards.All(id => m_cards(c).Any(x => x.InstanceId == id))
                    ? "" : "INVALID_XYZ_COST";
            public void Pay(EffectContext c, DuelCommand cmd, DuelChainLink link)
            {
                foreach (int id in cmd.Cards)
                {
                    var material = c.Card(id);
                    link.Costs.Add(material.Ref);
                    c.MoveAsCost(material, DuelZone.Graveyard);
                }
            }
        }

        // 候选数量决定可支付的最大张数；响应限制按实际支付卡的原种类生成。
        sealed class ResponseCost : IActivationCost
        {
            readonly Func<EffectContext,IEnumerable<DuelCardState>> m_source, m_targets;
            public ResponseCost(AtomNode n)
            {
                m_source = CompileSelector(n.Subject, n.Filter);
                m_targets = CompileSelector("OpponentMonsters", "EffectMonster");
            }
            public int MinCosts => 1;
            public int MaxCosts => int.MaxValue;
            public int DeckCardsConsumed => 0;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) => m_source(c).Where(x =>
                x.InstanceId != c.Source.InstanceId && !c.Engine.HasEffect(EffectRecordKind.BanishOpponentGraveyard, x.Owner, x));
            public bool CanPay(EffectContext c) => CostCandidates(c).Any() && m_targets(c).Any();
            public string Validate(EffectContext c, DuelCommand cmd) => cmd.Cards.Length > 0 &&
                cmd.Cards.Length <= m_targets(c).Count() && cmd.Cards.Distinct().Count() == cmd.Cards.Length
                && cmd.Cards.All(id => CostCandidates(c).Any(x => x.InstanceId == id)) ? "" : "INVALID_DROPLET_COST";
            public void Pay(EffectContext c, DuelCommand cmd, DuelChainLink link)
            {
                int mask = 0;
                foreach (int id in cmd.Cards)
                {
                    var card = c.Card(id);
                    mask |= 1 << ((int)c.Catalog.Get(card.DefinitionId).Kind - 1);
                    link.Costs.Add(card.Ref);
                    c.MoveAsCost(card, DuelZone.Graveyard);
                }
                link.Values["atom.responseCount"] = cmd.Cards.Length;
                c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.PreventResponses, Player = 1 - c.Player,
                    Value = mask, ChainId = c.State.CurrentChainId, ResponseToLink = link.Number });
            }
        }

        static AtomStep CompileGroupSelection(AtomNode n)
        {
            var choices = CompileSelector(n.Subject, n.Filter);
            string prompt = n.Prompt;
            return new AtomStep { Execute = (c, link) =>
            {
                if (!link.Values.Remove("atom.pickingGroup"))
                {
                    var targets = choices(c).ToArray();
                    int total = Math.Min(targets.Length, link.Values["atom.responseCount"]);
                    link.Values["atom.groupCount"] = total;
                    if (total == 0) return true;
                    link.Values["atom.pickingGroup"] = 1;
                    c.SelectCards(link, targets, prompt, total, total);
                    return false;
                }
                for (int i = 0; i < link.Selected.Count; i++)
                {
                    var x = c.Card(link.Selected[i]);
                    link.Values["atom.group.id." + i] = x.InstanceId;
                    link.Values["atom.group.generation." + i] = x.Generation;
                    link.Values["atom.group.atk." + x.InstanceId] = x.CurrentAtk;
                }
                return true;
            }};
        }

        static IEnumerable<DuelCardState> GroupMembers(EffectContext c, DuelChainLink l)
        {
            for (int i = 0; i < l.Values["atom.groupCount"]; i++)
            {
                var x = c.Card(l.Values["atom.group.id." + i]);
                if (x.Generation == l.Values["atom.group.generation." + i]) yield return x;
            }
        }

        static AtomStep CompileSkip(AtomNode n)
        {
            var phase = Named<DuelPhase>(n.Filter);
            return new AtomStep { Execute = (c, link) =>
            {
                c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.SkipPhase, Player = c.Player, Value = (int)phase,
                    ExpiresTurn = c.State.Turn + (c.State.TurnPlayer == c.Player ? 2 : 1), ExpiresPhase = phase });
                return true;
            }};
        }

        static AtomStep CompileReviveAfterDetach(AtomNode node)
        {
            string prompt = node.Prompt;
            bool Legal(EffectContext c, DuelCardState x) => c.Catalog.Get(x.DefinitionId).MonsterType != RuleMonsterType.Link;
            IEnumerable<DuelCardState> Choices(EffectContext c) => Owned(c, c.Player, DuelZone.Graveyard)
                .Where(x => Legal(c, x) && c.CanSpecialSummon(x, c.Player));
            return new AtomStep
            {
                Categories = EffectCategories.SpecialSummonFromGraveyard,
                CanActivate = c => Choices(c).Any() || c.Source.Materials.Select(c.Card).Any(x => Legal(c, x)
                    && !c.Engine.HasEffect(EffectRecordKind.BanishOpponentGraveyard, x.Owner, x)
                    && c.Engine.CanSpecialSummonConditions(x, c.Player, fromMaterial: true)
                    && c.Engine.GetSpecialSummonDestinations(c.Source, c.Player).Any()),
                Execute = (c, link) =>
                {
                    const string key = "atom.revive.id";
                    if (!link.Values.ContainsKey(key))
                    {
                        var candidates = Choices(c).ToArray();
                        if (candidates.Length == 0) return true;
                        link.Values[key] = 0;
                        c.SelectCards(link, candidates, prompt);
                        return false;
                    }
                    if (link.Values[key] == 0)
                    {
                        link.Values[key] = link.Selected[0];
                        var slots = c.Engine.GetSpecialSummonDestinations(c.Card(link.Selected[0]), c.Player);
                        c.OpenDecision(link, DecisionKind.ChooseZone, slots.Select(slot => new DecisionOption
                        {
                            Id = slot.ToString(CultureInfo.InvariantCulture), Value = slot.ToString(CultureInfo.InvariantCulture),
                            Label = "区域 " + slot
                        }), "选择区域");
                        return false;
                    }
                    c.SpecialSummon(c.Card(link.Values[key]), c.Player, int.Parse(link.Answers[0], CultureInfo.InvariantCulture),
                        CardPosition.FaceUpDefense);
                    link.Values.Remove(key);
                    return true;
                }
            };
        }

        static IEnumerable<DuelCardState> NamedMaterials(EffectContext c, DuelCardState fusion) =>
            c.Deck.Where(x => c.Engine.Rules.Get(fusion.DefinitionId).NamedFusionMaterials
                .Contains(c.Catalog.Get(x.DefinitionId).OriginalNameId));

        static AtomStep CompileSearchMaterials(AtomNode n)
        {
            int count = n.Value;
            string prompt = n.Prompt;
            return new AtomStep
            {
                Categories = EffectCategories.AddFromDeckToHand,
                Execute = (c, link) =>
                {
                    if (!link.Values.Remove("atom.materials.pending"))
                    {
                        int id = link.Values["atom.selected"];
                        if (id == 0) return true;
                        var options = NamedMaterials(c, c.Card(id)).ToArray();
                        int names = options.Select(x => c.Catalog.Get(x.DefinitionId).OriginalNameId).Distinct().Count();
                        if (names == 0) return true;
                        c.SelectCards(link, options, prompt, 1, Math.Min(count, names));
                        c.State.PendingDecision.UniqueOriginalNames = true;
                        link.Values["atom.materials.pending"] = 1;
                        return false;
                    }
                    foreach (int id in link.Selected)
                    {
                        var x = c.Card(id);
                        if (c.TryMove(x, DuelZone.Hand)) c.Reveal(x);
                    }
                    c.ShuffleDeck();
                    return true;
                }
            };
        }
    }
}
