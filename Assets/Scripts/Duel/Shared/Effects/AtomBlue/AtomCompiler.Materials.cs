using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        // 取除指示物与取除超量素材不同：同一张表侧卡可以一次承担两枚。
        sealed class CounterCost : IActivationCost
        {
            readonly string m_key;
            readonly int m_count;
            public CounterCost(string key, int count) { m_key = key; m_count = count; }
            public int MinCosts => 1;
            public int MaxCosts => m_count;
            public int DeckCardsConsumed => 0;
            int Count(DuelCardState card) => card.Counters.TryGetValue(m_key, out int count) ? count : 0;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) =>
                c.State.Cards.Where(x => DuelEngine.OnField(x) && Count(x) > 0);
            public bool CanPay(EffectContext c) => CostCandidates(c).Sum(Count) >= m_count;
            public string Validate(EffectContext c, DuelCommand command) =>
                command.Cards.Length >= 1 && command.Cards.Length <= m_count
                && command.Cards.Distinct().Count() == command.Cards.Length
                && command.Cards.All(id => CostCandidates(c).Any(x => x.InstanceId == id))
                && command.Cards.Sum(id => Count(c.Card(id))) >= m_count ? "" : "INSUFFICIENT_KAIJU_COUNTERS";
            public void Pay(EffectContext c, DuelCommand command, DuelChainLink link)
            {
                foreach (int id in command.Cards)
                    c.Card(id).Counters[m_key] -= command.Cards.Length == 1 ? m_count : 1;
            }
        }

        sealed class EquipSelection : IActivationCost
        {
            public int MinCosts => 1;
            public int MaxCosts { get; }
            public int DeckCardsConsumed => 0;
            public EquipSelection(int maximum) => MaxCosts = maximum;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) => c.State.Cards.Where(x =>
                x.Zone == DuelZone.SpellTrap && x.EquipTarget.Equals(c.SourceRef) && c.CanTarget(x));
            public bool CanPay(EffectContext c) => CostCandidates(c).Any();
            public string Validate(EffectContext c, DuelCommand command) =>
                command.Cards.Length >= MinCosts && command.Cards.Length <= MaxCosts
                && command.Cards.Distinct().Count() == command.Cards.Length
                && command.Cards.All(id => CostCandidates(c).Any(x => x.InstanceId == id)) ? "" : "INVALID_EQUIP_TARGETS";
            public void Pay(EffectContext c, DuelCommand command, DuelChainLink link) =>
                link.Targets.AddRange(command.Cards.Select(id => c.Card(id).Ref));
        }

        static bool SourceMonster(EffectContext c) => c.Source.Ref.Equals(c.SourceRef) && MonsterZone(c.Source);

        static AtomStep CompileAttach(AtomNode n)
        {
            var select = ResolveTargets(n);
            bool equips = n.Subject == "Target";
            return new AtomStep { Execute = (c, link) =>
            {
                if (!SourceMonster(c)) return true;
                foreach (var x in select(c, link).Where(x => c.IsAffected(x) && DuelEngine.OnField(x)
                    && (!equips || x.Zone == DuelZone.SpellTrap && x.EquipTarget.Equals(c.SourceRef))).ToArray())
                    c.AttachMaterial(x);
                return true;
            }};
        }

        static AtomStep CompileControl(AtomNode node)
        {
            var members = ResolveTargets(node);
            return new AtomStep { Execute = (c, link) =>
            {
                link.Values["atom.control"] = 0;
                var target = members(c, link).FirstOrDefault(c.IsAffected);
                if (target == null) return true;
                if (!link.Values.Remove("atom.control.pending"))
                {
                    var slots = AvailableMonsterSlots(c).ToArray();
                    if (slots.Length == 0 || !c.Engine.Rules.Get(target.DefinitionId)
                        .AllowsMonsterZoneEntry(target, c.Player, c.State, c.Catalog)) return true;
                    link.Values["atom.control.pending"] = 1;
                    c.OpenDecision(link, DecisionKind.ChooseZone, slots.Select(slot => new DecisionOption
                    {
                        Id = slot.ToString(CultureInfo.InvariantCulture), Value = slot.ToString(CultureInfo.InvariantCulture),
                        Label = "区域 " + (slot + 1)
                    }), "选择取得控制权的区域");
                    return false;
                }
                int oldController = target.Controller;
                if (c.Engine.TryMove(target, DuelZone.Monster, c.Player, int.Parse(link.Answers[0], CultureInfo.InvariantCulture),
                    target.Position, MoveCause.Effect, c.SourceRef, c.Player))
                {
                    link.Values["atom.control"] = 1;
                    c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.ReturnControl, Target = target.Ref,
                        Player = oldController, ExpiresTurn = c.State.Turn });
                }
                return true;
            }};
        }

        static AtomStep CompileChooseEventAttack(AtomNode node)
        {
            string prompt = node.Prompt;
            return new AtomStep { Execute = (c, link) =>
            {
                if (!link.Values.Remove("atom.eventAttack.pending"))
                {
                    var choices = c.State.LastCheckpointEvents.Where(f => f.GroupId == link.TriggerEvent.GroupId && DestroyedOtherXyz(c, f))
                        .Select(f => new DecisionOption
                        {
                            Id = f.Id.ToString(CultureInfo.InvariantCulture),
                            Value = c.Catalog.Get(f.Before.DefinitionId).Attack.ToString(CultureInfo.InvariantCulture),
                            Label = c.Catalog.Get(f.Before.DefinitionId).Name
                        }).ToArray();
                    if (choices.Length > 1)
                    {
                        link.Values["atom.eventAttack.pending"] = 1;
                        c.OpenDecision(link, DecisionKind.ChooseMode, choices, prompt);
                        return false;
                    }
                    link.Values["atom.eventAttack"] = c.Catalog.Get(link.TriggerEvent.Before.DefinitionId).Attack;
                }
                else link.Values["atom.eventAttack"] = int.Parse(link.Answers[0], CultureInfo.InvariantCulture);
                return true;
            }};
        }

        static AtomStep CompileChooseHandOrMaterial()
        {
            return new AtomStep { Categories = EffectCategories.AddFromDeckToHand, Execute = (c, link) =>
            {
                if (link.Values["atom.selected"] == 0) return true;
                var selected = c.Card(link.Values["atom.selected"]);
                if (selected.Generation != link.Values["atom.generation"] || selected.Zone != DuelZone.Deck) return true;
                if (!link.Values.Remove("atom.destination.pending"))
                {
                    var modes = new List<DecisionOption>();
                    if (!c.Engine.HasEffect(EffectRecordKind.PreventDeckToHand, c.Player))
                        modes.Add(new DecisionOption { Id = "hand", Value = "hand", Label = "加入手牌" });
                    if (SourceMonster(c))
                        modes.Add(new DecisionOption { Id = "material", Value = "material", Label = "作为超量素材" });
                    if (modes.Count == 0) return true;
                    link.Values["atom.destination.pending"] = 1;
                    c.OpenDecision(link, DecisionKind.ChooseMode, modes, "选择卡的去向");
                    return false;
                }
                if (link.Answers[0] == "hand")
                {
                    if (c.TryMove(selected, DuelZone.Hand, CardPosition.FaceDown)) c.Reveal(selected);
                }
                else if (SourceMonster(c)) c.AttachMaterial(selected);
                c.ShuffleDeck();
                return true;
            }};
        }

        // 每次执行前预留可被破坏的对象数。成功解放数作为下一步的选择上下限。
        static AtomStep CompileTributeAny(AtomNode node)
        {
            var select = CompileSelector(node.Subject, node.Filter);
            string prompt = node.Prompt;
            IEnumerable<DuelCardState> Available(EffectContext c, int paid)
            {
                int count = c.State.Cards.Count(DuelEngine.OnField);
                return select(c).Where(x => c.IsAffected(x) && count >= paid + 1 + (DuelEngine.OnField(x) ? 1 : 0));
            }
            return new AtomStep { CanActivate = c => Available(c, 0).Any(), Execute = (c, link) =>
            {
                const string key = "atom.tributes";
                if (link.Values.Remove("atom.tribute.pending"))
                {
                    var tribute = c.Card(link.Selected[0]);
                    if (c.IsAffected(tribute) && c.TryMove(tribute, DuelZone.Graveyard)) link.Values[key]++;
                    if (!Available(c, link.Values[key]).Any()) return true;
                    link.Values["atom.more.pending"] = 1;
                    c.OpenDecision(link, DecisionKind.YesNo, new[]
                    {
                        new DecisionOption { Id = "more", Value = "more", Label = "继续解放" },
                        new DecisionOption { Id = "finish", Value = "finish", Label = "完成解放并选择破坏" }
                    }, "是否继续解放怪兽？");
                    return false;
                }
                if (!link.Values.Remove("atom.more.pending")) link.Values[key] = 0;
                else if (link.Answers[0] != "more") return true;
                var options = Available(c, link.Values[key]).ToArray();
                if (options.Length == 0) return true;
                link.Values["atom.tribute.pending"] = 1;
                c.SelectCards(link, options, prompt);
                return false;
            }};
        }

        static AtomStep CompileDestroyByTribute(AtomNode node)
        {
            var select = CompileSelector(node.Subject, node.Filter);
            string prompt = node.Prompt;
            return new AtomStep { Execute = (c, link) =>
            {
                const string pending = "atom.tribute.destroy";
                int count = link.Values["atom.tributes"];
                if (count == 0) return true;
                if (!link.Values.ContainsKey(pending))
                {
                    var cards = select(c).ToArray();
                    if (cards.Length < count) return true;
                    link.Values[pending] = 1;
                    c.SelectCards(link, cards, prompt, count, count);
                    return false;
                }
                if (!c.DestroyMany(link, link.Selected.Select(c.Card), link.Step).Completed) return false;
                link.Values.Remove(pending);
                return true;
            }};
        }
    }
}
