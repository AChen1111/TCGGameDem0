using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        static readonly string[] ExtraSubjects =
        {
            "AllGraveyards", "FieldOrGraveyard", "OpponentFieldOrGraveyard",
            "OwnHandOrDeck", "OwnHandOrField", "OwnMaterials"
        };

        static Func<EffectContext, IEnumerable<DuelCardState>> CompileExtraSelector(string subject) => subject switch
        {
            "AllGraveyards" => c => c.State.Cards.Where(x => x.Zone == DuelZone.Graveyard),
            "FieldOrGraveyard" => c => c.State.Cards.Where(x => x.Zone == DuelZone.Graveyard || DuelEngine.OnField(x)),
            "OpponentFieldOrGraveyard" => c => c.State.Cards.Where(x => x.Zone == DuelZone.Graveyard
                ? x.Owner != c.Player : DuelEngine.OnField(x) && x.Controller != c.Player),
            "OwnHandOrDeck" => c => Owned(c, c.Player, DuelZone.Hand, DuelZone.Deck),
            "OwnHandOrField" => c => c.State.Cards.Where(x => x.Controller == c.Player
                && (x.Zone == DuelZone.Hand || DuelEngine.OnField(x))),
            "OwnMaterials" => c => c.Source.Materials.Select(c.Card),
            _ => throw new FormatException("未知卡牌选择范围 " + subject)
        };

        static readonly string[] ExtraFilters = { "Counter=predator", "LinkMonster", "NonNormalSummon", "AttackPosition",
            "CurrentAttribute=16", "CurrentLevel>=2" };
        static bool IsExtraTerm(string term) => term == "LinkMonster" || term == "NonNormalSummon" || term == "AttackPosition"
            || term.StartsWith("Counter=", StringComparison.Ordinal)
            || term.StartsWith("CurrentAttribute=", StringComparison.Ordinal)
            || term.StartsWith("CurrentLevel>=", StringComparison.Ordinal);

        static Func<EffectContext, DuelCardState, bool> CompileExtraTerm(string term)
        {
            switch (term)
            {
                case "LinkMonster": return (c, x) => c.Catalog.Get(x.DefinitionId).MonsterType == RuleMonsterType.Link;
                case "NonNormalSummon": return (c, x) => x.SummonMethod != SummonMethod.Normal;
                case "AttackPosition": return (c, x) => x.Position == CardPosition.FaceUpAttack;
            }
            string value = term.Substring(term.IndexOf('=') + 1);
            if (term.StartsWith("Counter=", StringComparison.Ordinal) && value.Length > 0)
                return (c, x) => x.Counters.TryGetValue(value, out int count) && count > 0;
            if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            {
                if (term.StartsWith("CurrentAttribute=", StringComparison.Ordinal))
                    return (c, x) => (x.CurrentAttribute & number) != 0;
                if (term.StartsWith("CurrentLevel>=", StringComparison.Ordinal))
                    return (c, x) => x.CurrentLevel >= number;
            }
            throw new FormatException("未知筛选条件 " + term);
        }

        static readonly string[] ExtraCosts = { "TributeCost", "DetachMaterial", "SelectSecondTarget", "PayHalfRoundUp", "DeclareName" };
        static IActivationCost CompileExtraCost(AtomNode node)
        {
            switch (node.Op)
            {
                case "TributeCost" when node.Value == 1: return new TributeChoiceCost(CompileSelector(node.Subject, node.Filter));
                case "DetachMaterial" when node.Value > 0: return new DetachCost(node);
                case "SelectSecondTarget" when node.Value == 1:
                    return new AdditionalTarget(CompileSelector(node.Subject, node.Filter));
                case "PayHalfRoundUp": return new PayHalfRoundUp();
                case "DeclareName": return new DeclareNameCost(node.Filter);
                default: throw new FormatException("未知代价或选择数量 " + node.Op);
            }
        }

        sealed class DeclareNameCost : IActivationCost
        {
            public RuleCardKind Kind { get; }
            public DeclareNameCost(string scope) => Kind = scope == "OwnDeck" ? (RuleCardKind)0 : Named<RuleCardKind>(scope);
            public int MinCosts => 0;
            public int MaxCosts => 0;
            public int DeckCardsConsumed => 0;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext context) => Array.Empty<DuelCardState>();
            public IEnumerable<string> Names(EffectContext c) => Kind == 0
                ? c.Deck.Select(card => c.Catalog.Get(card.DefinitionId).OriginalNameId).Distinct(StringComparer.Ordinal)
                : c.Catalog.DeclarationNames.Where(name => name.Kind == Kind).Select(name => name.NameId);
            public bool CanPay(EffectContext c) => Names(c).Any();
            public string Validate(EffectContext c, DuelCommand command) =>
                Names(c).Contains(command.NameId) ? "" : "INVALID_DECLARED_NAME";
            public void Pay(EffectContext c, DuelCommand command, DuelChainLink link) =>
                link.StringValues["declared-name"] = command.NameId;
        }

        sealed class PayHalfRoundUp : IActivationCost
        {
            public int MinCosts => 0;
            public int MaxCosts => 0;
            public int DeckCardsConsumed => 0;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) => Array.Empty<DuelCardState>();
            public bool CanPay(EffectContext c) => c.State.Players[c.Player].LifePoints >= 2;
            public string Validate(EffectContext c, DuelCommand command) => command.Cards.Length == 0 ? "" : "NO_ACTIVATION_COST";
            public void Pay(EffectContext c, DuelCommand command, DuelChainLink link) => c.State.Players[c.Player].LifePoints /= 2;
        }

        // 与现有 IActivationSelectedTargets 协议保持一致，第二组选择经 Cards 提交，记录为对象而非代价。
        sealed class AdditionalTarget : IActivationCost
        {
            readonly Func<EffectContext, IEnumerable<DuelCardState>> m_select;
            public AdditionalTarget(Func<EffectContext, IEnumerable<DuelCardState>> select) => m_select = select;
            public int MinCosts => 1;
            public int MaxCosts => 1;
            public int DeckCardsConsumed => 0;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) => m_select(c).Where(c.CanTarget);
            public bool CanPay(EffectContext c) => CostCandidates(c).Any();
            public string Validate(EffectContext c, DuelCommand command) => command.Cards.Length == 1
                && command.Cards[0] != command.TargetId && CostCandidates(c).Any(x => x.InstanceId == command.Cards[0])
                    ? "" : "INVALID_EFFECT_TARGET";
            public void Pay(EffectContext c, DuelCommand command, DuelChainLink link)
            {
                link.Targets.Add(c.Card(command.Cards[0]).Ref);
                if (link.Targets.Any(reference => c.Card(reference.InstanceId).Zone == DuelZone.Graveyard))
                    link.Categories |= EffectCategories.AddFromGraveyardToHandDeckExtra;
            }
        }

        sealed class TributeChoiceCost : IActivationCost
        {
            readonly Func<EffectContext, IEnumerable<DuelCardState>> m_select;
            public TributeChoiceCost(Func<EffectContext, IEnumerable<DuelCardState>> select) => m_select = select;
            public int MinCosts => 1;
            public int MaxCosts => 1;
            public int DeckCardsConsumed => 0;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) => m_select(c);
            public bool CanPay(EffectContext c) => m_select(c).Any();
            public string Validate(EffectContext c, DuelCommand command) =>
                command.Cards.Length == 1 && m_select(c).Any(x => x.InstanceId == command.Cards[0]) ? "" : "INVALID_TRIBUTE";
            public void Pay(EffectContext c, DuelCommand command, DuelChainLink link)
            {
                var card = c.Card(command.Cards[0]);
                link.Costs.Add(card.Ref);
                c.Move(card, DuelZone.Graveyard, cause: MoveCause.Tribute);
            }
        }
    }
}
