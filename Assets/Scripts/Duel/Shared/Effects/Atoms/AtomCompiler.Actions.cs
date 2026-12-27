using System;
using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        static IActivationCost CompileCost(AtomNode node)
        {
            switch (node.Op)
            {
                case "DiscardSelf" when (node.Subject == "" || node.Subject == "Source") && node.Filter.Length == 0:
                    return new MoveCost(DuelZone.Graveyard, true, c => Array.Empty<DuelCardState>());
                case "Discard" when node.Subject == "OwnHand" && node.Value == 1:
                    return new MoveCost(DuelZone.Graveyard, false, CompileSelector(node.Subject, node.Filter));
                case "BanishSelf" when (node.Subject == "" || node.Subject == "Source") && node.Filter.Length == 0:
                    return new MoveCost(DuelZone.Banished, true, c => Array.Empty<DuelCardState>());
                case "BanishCost" when node.Value == 1:
                    return new MoveCost(DuelZone.Banished, false, CompileSelector(node.Subject, node.Filter));
                case "PayHalfLP" when node.Subject == "" || node.Subject == "Self": return new LifeCost(0);
                case "PayLP" when (node.Subject == "" || node.Subject == "Self") && node.Value > 0: return new LifeCost(node.Value);
                case "ReleaseSelf" when node.Subject == "" || node.Subject == "Source":
                    return new MoveCost(DuelZone.Graveyard, true, c => Array.Empty<DuelCardState>(), true);
                case "BanishTopFaceDown" when node.Subject == "OwnDeck" && node.Value > 0 && node.Filter.Length == 0:
                    return new BanishTopCardsCost(node.Value);
                default:
                    if (BlueCosts.Contains(node.Op)) return CompileBlueCost(node);
                    if (HeroCosts.Contains(node.Op)) return CompileHeroCost(node);
                    if (SkyCosts.Contains(node.Op)) return CompileSkyCost(node);
                    if (ExtraCosts.Contains(node.Op)) return CompileExtraCost(node);
                    throw new FormatException("代价或数量不支持：" + node.Op);
            }
        }

        sealed class LifeCost : IActivationCost
        {
            readonly int m_amount;
            public LifeCost(int amount) => m_amount = amount;
            public int MinCosts => 0;
            public int MaxCosts => 0;
            public int DeckCardsConsumed => 0;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) => Array.Empty<DuelCardState>();
            public bool CanPay(EffectContext c) => c.State.Players[c.Player].LifePoints > Math.Max(1, m_amount);
            public string Validate(EffectContext c, DuelCommand command) => command.Cards.Length == 0 ? "" : "NO_ACTIVATION_COST";
            public void Pay(EffectContext c, DuelCommand command, DuelChainLink link)
            {
                var player = c.State.Players[c.Player];
                player.LifePoints -= m_amount == 0 ? player.LifePoints / 2 : m_amount;
            }
        }

        sealed class MoveCost : IActivationCost
        {
            readonly bool m_self;
            readonly DuelZone m_destination;
            readonly bool m_release;
            readonly Func<EffectContext, IEnumerable<DuelCardState>> m_candidates;
            public MoveCost(DuelZone destination, bool self, Func<EffectContext, IEnumerable<DuelCardState>> candidates,
                bool release = false)
            { m_destination = destination; m_self = self; m_candidates = candidates; m_release = release; }
            public int MinCosts => m_self ? 0 : 1;
            public int MaxCosts => MinCosts;
            public int DeckCardsConsumed => 0;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) =>
                m_candidates(c).Where(x => x.InstanceId != c.Source.InstanceId);
            public bool CanPay(EffectContext c) => !m_self ? CostCandidates(c).Any()
                : m_release ? DuelEngine.OnField(c.Source)
                : m_destination == DuelZone.Banished ? c.Source.Zone != DuelZone.Banished : c.Source.Zone == DuelZone.Hand;
            public string Validate(EffectContext c, DuelCommand command) => command.Cards.Length == MinCosts
                && (m_self || CostCandidates(c).Any(x => x.InstanceId == command.Cards[0])) ? "" :
                    m_destination == DuelZone.Graveyard ? "INVALID_DISCARD_COST" : "INVALID_BANISH_COST";
            public void Pay(EffectContext c, DuelCommand command, DuelChainLink link)
            {
                var card = m_self ? c.Source : c.Card(command.Cards[0]);
                link.Costs.Add(card.Ref);
                c.MoveAsCost(card, m_destination);
            }
        }

        static AtomStep CompileStep(AtomNode node)
        {
            // 这些选择动作会根据条件决定发动资格，并在无候选时写入结果。由各自编译器验证条件。
            if (node.Op == "AskIfCount" || node.Op == "SearchToHand" || node.Op == "SendChoiceToGrave"
                || node.Op == "SpecialSummonChoice" || node.Op == "SummonDefenseChoice"
                || node.Op == "SummonExtraZone" || node.Op == "RecoverTarget") return CompileExtraAction(node);
            var step = ExtraOperations.Contains(node.Op) ? CompileExtraAction(node) : CompileAction(node);
            if (node.Condition == "" || node.Condition == "Always") return step;
            Func<DuelChainLink, bool> condition = node.Condition switch
            {
                "Destroyed" => l => l.Values["atom.destroyed"] > 0,
                "NotDestroyed" => l => l.Values["atom.destroyed"] == 0,
                "Moved" => PreviousMoveSucceeded,
                "NotMoved" => l => !PreviousMoveSucceeded(l),
                "Accepted" => l => l.Values["atom.accepted"] == 1,
                "Declined" => l => l.Values["atom.accepted"] == 0,
                "Negated" => l => l.Values["atom.negated"] != 0,
                "NegatedWithSetCost" when node.Value > 0 => l => l.Values["atom.negated"] != 0 && l.Values["atom.costSet"] == 1,
                "ControlTaken" => l => l.Values["atom.control"] != 0,
                _ => throw new FormatException("不支持的结算条件：" + node.Condition)
            };
            return new AtomStep
            {
                Categories = step.Categories,
                Execute = (c, link) => !condition(link) || step.Execute(c, link)
            };
        }

        static AtomStep CompileAction(AtomNode node)
        {
            if (BlueOperations.Contains(node.Op)) return CompileBlueAction(node);
            if (HeroOperations.Contains(node.Op)) return CompileHeroAction(node);
            if (SkyOperations.Contains(node.Op)) return CompileSkyAction(node);
            if (s_playerEffects.Contains(node.Op)) return CompilePlayerEffect(node);
            int amount = node.Value;
            switch (node.Op)
            {
                case "GrantEffect":
                case "CopyEffect":
                case "RemoveEffect": return CompileGrantAction(node);
                case "Draw":
                {
                    if (amount <= 0 || node.ValueFrom.Length != 0) throw new FormatException("抽卡数量必须为正整数常量");
                    bool self = IsSelf(node);
                    int Player(EffectContext c) => self ? c.Player : 1 - c.Player;
                    return new AtomStep
                    {
                        Categories = EffectCategories.AddFromDeckToHand,
                        CanActivate = c => !c.Engine.HasEffect(EffectRecordKind.PreventDeckToHand, Player(c))
                            && c.State.Players[Player(c)].Deck.Count >= amount,
                        Execute = (c, link) => { c.Engine.Draw(Player(c), amount); return true; }
                    };
                }
                case "Damage":
                case "RecoverLP":
                {
                    bool heal = node.Op == "RecoverLP", self = IsSelf(node);
                    if (amount <= 0) throw new FormatException("伤害、回复量或倍率必须为正数");
                    var value = CompileValue(node);
                    return new AtomStep { Execute = (c, link) =>
                    {
                        int player = self ? c.Player : 1 - c.Player;
                        int points = value(c, link);
                        if (heal) c.Recover(player, points);
                        else c.Engine.Damage(player, points);
                        return true;
                    }};
                }
                case "Destroy":
                {
                    var select = ResolveTargets(node);
                    return new AtomStep { Execute = (c, link) =>
                    {
                        var operation = c.DestroyMany(link, select(c, link), link.Step);
                        if (!operation.Completed) return false;
                        link.Values["atom.destroyed"] = operation.Destroyed.Count;
                        link.Values["atom.originalAttack"] = operation.DestroyedBefore
                            .Sum(x => Math.Max(0, c.Catalog.Get(x.DefinitionId).Attack));
                        return true;
                    }};
                }
                case "NegateEffect":
                case "NegateActivation":
                {
                    if (node.Subject != "ChainTop") throw new FormatException("无效对象必须为响应的链节");
                    bool activation = node.Op == "NegateActivation";
                    return new AtomStep { Execute = (c, link) =>
                    {
                        var previous = c.State.Chain.First(x => x.Number == link.Values["responded-link"]);
                        if (activation) previous.ActivationNegated = true;
                        link.Values["atom.negated"] = activation || c.Engine.TryNegateEffect(previous, c.SourceRef) ? 1 : 0;
                        return true;
                    }};
                }
                case "Ask":
                {
                    string prompt = node.Prompt;
                    return new AtomStep { Execute = (c, link) =>
                    {
                        if (!link.Values.Remove("atom.asking"))
                        {
                            link.Values["atom.asking"] = 1;
                            c.OpenDecision(link, DecisionKind.YesNo,
                                new[] { new DecisionOption { Id = "yes", Value = "yes", Label = "是" },
                                        new DecisionOption { Id = "no", Value = "no", Label = "否" } }, prompt);
                            return false;
                        }
                        link.Values["atom.accepted"] = link.Answers[0] == "yes" ? 1 : 0;
                        return true;
                    }};
                }
                case "Select":
                {
                    if (amount < 0 || amount > 1 || node.ValueFrom.Length != 0)
                        throw new FormatException("结算选卡一次只能选择一张");
                    bool declared = node.Filter == "DeclaredName";
                    var select = CompileSelector(node.Subject, declared ? "" : node.Filter);
                    string prompt = node.Prompt.Length == 0 ? "选择卡牌" : node.Prompt;
                    return new AtomStep { Execute = (c, link) =>
                    {
                        if (!link.Values.Remove("atom.selecting"))
                        {
                            var candidates = select(c).Where(card => !declared || c.Catalog.Get(card.DefinitionId).OriginalNameId
                                == link.StringValues["declared-name"]).ToArray();
                            link.Values["atom.selected"] = 0;
                            if (candidates.Length == 0) return true;
                            link.Values["atom.selecting"] = 1;
                            c.SelectCards(link, candidates, prompt);
                            return false;
                        }
                        // 后续选择会重写 link.Selected。这里保留实体及世代，移区后不追踪为原目标。
                        var selected = c.Card(link.Selected[0]);
                        link.Values["atom.selected"] = selected.InstanceId;
                        link.Values["atom.generation"] = selected.Generation;
                        return true;
                    }};
                }
                case "Shuffle": return new AtomStep { Execute = (c, link) => { c.ShuffleDeck(); return true; } };
                case "Reveal":
                {
                    var select = ResolveTargets(node);
                    return new AtomStep { Execute = (c, link) =>
                    {
                        foreach (var card in select(c, link)) c.Reveal(card);
                        return true;
                    }};
                }
                case "ReturnToHand":
                case "SendToGrave":
                case "Banish":
                {
                    var select = ResolveTargets(node);
                    DuelZone destination = node.Op == "ReturnToHand" ? DuelZone.Hand
                        : node.Op == "SendToGrave" ? DuelZone.Graveyard : DuelZone.Banished;
                    return new AtomStep
                    {
                        Categories = destination == DuelZone.Banished && node.Filter == "InGraveyard"
                            ? EffectCategories.BanishFromGraveyard : EffectCategories.None,
                        Execute = (c, link) =>
                    {
                        int moved = 0;
                        foreach (var card in select(c, link).ToArray())
                            if (c.IsAffected(card) && c.TryMove(card, destination) && card.Zone == destination)
                            {
                                link.Values["atom.movedCard"] = card.InstanceId;
                                link.Values["atom.movedGeneration"] = card.Generation;
                                moved++;
                            }
                        link.Values[MoveSucceeded] = moved;
                        return true;
                    }};
                }
                default: return CompileModifier(node);
            }
        }

        static Func<EffectContext, DuelChainLink, IEnumerable<DuelCardState>> ResolveTargets(AtomNode node)
        {
            var filter = CompileFilter(node.Filter);
            switch (node.Subject)
            {
                case "SelectedGroup": return (c, link) => GroupMembers(c, link).Where(x => filter(c, x));
                case "Target": return (c, link) => c.State.Cards.Where(x => link.Targets.Contains(x.Ref) && filter(c, x));
                case "ChainSource": return (c, link) =>
                {
                    var previous = c.State.Chain.First(x => x.Number == link.Values["responded-link"]);
                    return c.State.Cards.Where(x => x.Ref.Equals(previous.Source) && filter(c, x));
                };
                case "BattleOpponent": return (c, link) => c.State.Cards.Where(x =>
                    x.Ref.Equals(link.TriggerEvent.BattleAttacker.Equals(link.Source) ? link.TriggerEvent.BattleTarget
                        : link.TriggerEvent.BattleAttacker) && filter(c, x));
                case "StoredAndSelected": return (c, link) => c.State.Cards.Where(x =>
                    (x.InstanceId == link.Values["atom.stored"] && x.Generation == link.Values["atom.storedGeneration"]
                    || x.InstanceId == link.Values["atom.selected"] && x.Generation == link.Values["atom.generation"]) && filter(c, x))
                    .OrderBy(x => x.InstanceId == link.Values["atom.stored"] ? 0 : 1);
                case "Selected": return (c, link) => c.State.Cards.Where(x => x.InstanceId == link.Values["atom.selected"]
                    && x.Generation == link.Values["atom.generation"] && filter(c, x));
                case "Source": return (c, link) => c.State.Cards.Where(x => x.Ref.Equals(c.SourceRef) && filter(c, x));
                default:
                    var select = CompileSelector(node.Subject, node.Filter);
                    return (c, link) => select(c);
            }
        }
    }
}
