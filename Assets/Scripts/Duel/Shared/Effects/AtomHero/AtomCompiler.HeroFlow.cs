using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        sealed class OnFieldEndHandler : TriggerHandler, IPhaseAbility
        {
            public OnFieldEndHandler(ActivationPlan plan, Func<EffectContext,DuelEvent,bool> trigger)
                : base(plan, trigger) { }
            public bool AllowsPhase(EffectContext c) => c.State.Phase == DuelPhase.End;
        }

        // 面板快照保存当前链节临时可见的手卡，只恢复检查后仍未移区的副本。
        static AtomStep CompileInspect(AtomNode node)
        {
            var choose = CompileAction(new AtomNode { Op = "Select", Subject = node.Subject, Filter = node.Filter, Prompt = node.Prompt });
            var hand = CompileSelector(node.Subject, "");
            return new AtomStep
            {
                CanActivate = c => hand(c).Any(),
                Execute = (c, link) =>
                {
                    if (!link.Values.ContainsKey("atom.selecting"))
                    {
                        foreach (var x in hand(c).ToArray())
                        {
                            link.Values["inspect.generation." + x.InstanceId] = x.Generation;
                            link.Values["inspect.mask." + x.InstanceId] = x.RevealedToMask;
                            x.RevealedToMask |= 1 << c.Player;
                            c.Reveal(x);
                        }
                    }
                    return choose.Execute(c, link);
                }
            };
        }

        static AtomStep CompileCompare(AtomNode node)
        {
            int damage = node.Value;
            var allies = CompileSelector(node.Subject, node.Filter);
            return new AtomStep { Execute = (c, link) =>
            {
                int selected = link.Values["atom.selected"];
                if (selected > 0)
                {
                    var monster = c.Card(selected);
                    if (allies(c).Any(x => x.CurrentAtk >= monster.CurrentAtk))
                    {
                        var operation = c.DestroyMany(link, new[] { monster }, link.Step);
                        if (!operation.Completed) return false;
                        if (operation.Destroyed.Count > 0) c.Engine.Damage(1 - c.Player, damage);
                    }
                    else c.Engine.Damage(c.Player, damage);
                }
                foreach (var x in c.State.Cards)
                    if (link.Values.TryGetValue("inspect.generation." + x.InstanceId, out int g) && x.Generation == g)
                        x.RevealedToMask = link.Values["inspect.mask." + x.InstanceId];
                return true;
            }};
        }

        static AtomStep CompileNameNegate(bool moved, int typeMask, string duration)
        {
            if (duration != "Turn" && duration != "NextTurn") throw new FormatException("同名无效需要明确期限");
            return new AtomStep { Execute = (c, link) =>
            {
                if (moved && !PreviousMoveSucceeded(link)) return true;
                string name = moved ? c.Catalog.Get(c.Card(link.Values["atom.movedCard"]).DefinitionId).OriginalNameId
                    : link.StringValues["declared-name"];
                c.AddEffect(new DuelEffectRecord
                {
                    Kind = EffectRecordKind.NameNegate, NameId = name, Value = typeMask,
                    ExpiresTurn = c.State.Turn + (duration == "NextTurn" ? 1 : 0)
                });
                return true;
            }};
        }

        static AtomStep CompileStatCopy()
        {
            return new AtomStep { Execute = (c, link) =>
            {
                if (!PreviousMoveSucceeded(link) || !SourceMonster(c)) return true;
                var x = c.Card(link.Values["atom.movedCard"]);
                if (x.Generation != link.Values["atom.movedGeneration"] || x.Zone != DuelZone.Graveyard) return true;
                void Set(EffectRecordKind kind, int value) => c.AddEffect(new DuelEffectRecord
                {
                    Kind = kind, Target = c.SourceRef, Value = value,
                    ExpiresTurn = c.State.Turn, ResetIfSourceNegated = true
                });
                Set(EffectRecordKind.SetAttribute, x.CurrentAttribute);
                Set(EffectRecordKind.SetAttack, x.CurrentAtk);
                if (x.CurrentDef.HasValue) Set(EffectRecordKind.SetDefense, x.CurrentDef.Value);
                return true;
            }};
        }

        static AtomStep CompileSetFromGrave()
        {
            IEnumerable<int> Slots(EffectContext c) => Enumerable.Range(0,5).Where(slot => c.Engine.FreeSpellSlot(c.Player, slot));
            return new AtomStep { CanActivate = c => Slots(c).Any(), Execute = (c, link) =>
            {
                var target = c.State.Cards.FirstOrDefault(x => link.Targets.Contains(x.Ref) && x.Zone == DuelZone.Graveyard);
                if (target == null) return true;
                if (!link.Values.Remove("atom.setPending"))
                {
                    var options = Slots(c).Select(slot => new DecisionOption { DestinationZone = DuelZone.SpellTrap,
                        Id = slot.ToString(CultureInfo.InvariantCulture), Value = slot.ToString(CultureInfo.InvariantCulture),
                        Label = "区域 " + slot }).ToArray();
                    if (options.Length == 0) return true;
                    link.Values["atom.setPending"] = 1;
                    c.OpenDecision(link, DecisionKind.ChooseZone, options, "选择盖放区域");
                    return false;
                }
                c.Engine.Move(target, DuelZone.SpellTrap, c.Player, int.Parse(link.Answers[0], CultureInfo.InvariantCulture),
                    CardPosition.FaceDown, MoveCause.Effect, c.SourceRef, c.Player);
                target.SetTurn = c.State.Turn;
                return true;
            }};
        }

        static AtomStep CompileByAttribute(AtomNode n)
        {
            string prompt = n.Prompt;
            return new AtomStep { Execute = (c, link) =>
            {
                const string key = "atom.transform.target";
                if (!link.Values.ContainsKey(key))
                {
                    var target = c.State.Cards.FirstOrDefault(card => card.Ref.Equals(link.Targets[0]) && DuelEngine.OnField(card));
                    if (target == null || !c.IsAffected(target)) return true;
                    int attribute = DuelEngine.IsPublic(target) ? target.CurrentAttribute : c.Catalog.Get(target.DefinitionId).Attribute;
                    c.Move(target, DuelZone.Graveyard);
                    if (DuelEngine.OnField(target)) return true;
                    var candidates = MaskedChoices(c, attribute).ToArray();
                    if (candidates.Length == 0) return true;
                    link.Values[key] = 0;
                    c.SelectCards(link, candidates, prompt);
                    return false;
                }
                if (link.Values[key] == 0) link.Values[key] = link.Selected[0];
                if (!ResumeFlow(c, link, step => EffectSummonFlow.Resume(c, step, c.Card(link.Values[key]), 0,
                    method: SummonMethod.MaskChange))) return false;
                link.Values.Remove(key);
                return true;
            }};
        }

        static AtomStep CompileSummonIgnoringConditions(AtomNode n)
        {
            var select = CompileSelector(n.Subject, n.Filter);
            string prompt = n.Prompt;
            IEnumerable<DuelCardState> Candidates(EffectContext c) => select(c).Where(card =>
                c.Engine.CanSpecialSummonConditions(card, c.Player, ignore: true)
                && (c.Engine.GetSpecialSummonDestinations(card, c.Player).Any() || c.Source.Zone == DuelZone.Monster
                    || card.Zone == DuelZone.ExtraDeck && c.Source.Zone == DuelZone.ExtraMonster));
            return new AtomStep
            {
                Categories = EffectCategories.SpecialSummonFromDeck,
                CanActivate = c => Candidates(c).Any(),
                Execute = (c, link) =>
                {
                    const string key = "atom.ignore.target";
                    if (!link.Values.ContainsKey(key))
                    {
                        var candidates = Candidates(c).ToArray();
                        if (candidates.Length == 0) return true;
                        link.Values[key] = 0;
                        c.SelectCards(link, candidates, prompt);
                        return false;
                    }
                    if (link.Values[key] == 0)
                    {
                        link.Values[key] = link.Selected[0];
                        link.Values["atom.ignore.deck"] = c.Card(link.Values[key]).Zone == DuelZone.Deck ? 1 : 0;
                    }
                    if (!ResumeFlow(c, link, step => EffectSummonFlow.Resume(c, step, c.Card(link.Values[key]), 0,
                        ignore: true))) return false;
                    if (link.Values["atom.ignore.deck"] == 1) c.ShuffleDeck();
                    link.Values.Remove(key);
                    return true;
                }
            };
        }
    }
}
