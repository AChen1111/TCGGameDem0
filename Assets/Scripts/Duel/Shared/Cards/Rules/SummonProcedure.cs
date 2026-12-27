using System;
using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    /// <summary>不入连锁的召唤手续。不同卡可复用同一个模板并指定自己的公开条件、系列和次数。</summary>
    [Serializable]
    public sealed class SummonProcedure
    {
        public string Id = "";
        public string Op = "";
        public string Filter = "";
        public int SetCode;
        public bool OncePerTurn;
        public bool RequireOpponentExtraWindow;
        public bool LockFurtherSummons;

        public static string[] Operations() =>
            new[] { "RevealHand", "TributeOpponent", "OpponentHasSet", "BanishPair", "OverlayHighest" };

        public void Validate(string cardId) => Compile(cardId);

        internal ConfiguredSummonProcedure Compile(string cardId)
        {
            ValidateId(cardId, Id);
            if (!Operations().Contains(Op)) throw new FormatException(Id + " 召唤手续类型无效：" + Op);
            bool usesSet = Op == "TributeOpponent" || Op == "OpponentHasSet";
            if (usesSet ? SetCode < 1 || SetCode > 65535 : SetCode != 0)
                throw new FormatException(Id + " 召唤手续的系列编号无效");
            if (Op == "OpponentHasSet" && Filter.Length != 0)
                throw new FormatException(Id + " 检查对方持有系列时无须配置解放对象");
            if (Op != "OverlayHighest" && (RequireOpponentExtraWindow || LockFurtherSummons))
                throw new FormatException(Id + " 叠放时点与后续召唤限制仅支持叠放手续");
            return new ConfiguredSummonProcedure(this);
        }

        internal static void ValidateId(string cardId, string id)
        {
            string prefix = cardId + ".";
            if (!id.StartsWith(prefix, StringComparison.Ordinal) || id.Length == prefix.Length
                || id.Skip(prefix.Length).Any(c => !char.IsLetterOrDigit(c) && c != '-' && c != '_'))
                throw new FormatException(cardId + " 的召唤规则编号无效：" + id);
        }
    }

    public static partial class AtomCompiler
    {
        // 与战斗原子共用筛选器语法，避免召唤和效果对同一张卡采用两套判定。
        internal static Func<EffectContext, DuelCardState, bool> CompileProcedureFilter(string expression) =>
            CompileFilter(expression);
    }

    internal sealed class ConfiguredSummonProcedure : ICardSummonProcedure
    {
        public string Id { get; }
        readonly string m_op;
        readonly int m_set;
        readonly bool m_once;
        readonly bool m_requireWindow;
        readonly bool m_lockSummons;
        readonly Func<EffectContext, DuelCardState, bool> m_filter;
        readonly string m_pending;

        internal ConfiguredSummonProcedure(SummonProcedure data)
        {
            Id = data.Id;
            m_op = data.Op;
            m_set = data.SetCode;
            m_once = data.OncePerTurn;
            m_requireWindow = data.RequireOpponentExtraWindow;
            m_lockSummons = data.LockFurtherSummons;
            m_filter = AtomCompiler.CompileProcedureFilter(data.Filter);
            m_pending = "pending:" + Id;
        }

        string UsageKey(EffectContext c) => c.Player + ":" + Id;

        static bool OnMonsterZone(DuelCardState x) =>
            x.Zone == DuelZone.Monster || x.Zone == DuelZone.ExtraMonster;

        bool HasSet(EffectContext c, int controller) => c.State.Cards.Any(x =>
            x.Controller == controller && OnMonsterZone(x) && DuelEngine.IsPublic(x)
            && c.Catalog.Get(x.DefinitionId).BelongsTo(m_set));

        static IEnumerable<int> FreeSlots(EffectContext c, int controller, int tributeId = 0) =>
            Enumerable.Range(0, 5).Where(slot => !c.State.Cards.Any(x =>
                x.Zone == DuelZone.Monster && x.Controller == controller && x.Slot == slot && x.InstanceId != tributeId));

        static int OverlaySlot(DuelCardState x) => x.Zone == DuelZone.ExtraMonster ? x.Slot + 5 : x.Slot;

        bool IsPair(EffectContext c, DuelCardState first, DuelCardState second) =>
            ((first.Controller == c.Player && DuelEngine.OnField(first) && DuelEngine.IsPublic(first)
                && second.Owner == c.Player && second.Zone == DuelZone.Graveyard)
             || (second.Controller == c.Player && DuelEngine.OnField(second) && DuelEngine.IsPublic(second)
                && first.Owner == c.Player && first.Zone == DuelZone.Graveyard))
            && m_filter(c, first) && m_filter(c, second) && first.CurrentAttribute == second.CurrentAttribute
            && c.Catalog.Get(first.DefinitionId).Level != c.Catalog.Get(second.DefinitionId).Level;

        DuelAction Build(EffectContext c)
        {
            var source = c.Source;
            bool fromExtra = m_op == "OverlayHighest" || m_op == "BanishPair";
            if (source.Zone != (fromExtra ? DuelZone.ExtraDeck : DuelZone.Hand)
                || m_once && c.State.UsedAbilities.ContainsKey(UsageKey(c))) return null;
            var action = new DuelAction
            {
                Id = "procedure:" + source.InstanceId + ":" + Id,
                Kind = DuelCommandKind.SpecialSummon, AbilityId = Id, Card = c.SourceRef,
                Positions = new List<CardPosition> { CardPosition.FaceUpAttack, CardPosition.FaceUpDefense }
            };
            switch (m_op)
            {
                case "RevealHand":
                    action.SelectionCards = c.State.Cards.Where(x => x.Controller == c.Player && x.Zone == DuelZone.Hand
                        && x.InstanceId != source.InstanceId && m_filter(c, x)).Select(x => x.Ref).ToList();
                    action.MinSelections = action.MaxSelections = 1;
                    action.Slots = c.Engine.GetSpecialSummonDestinations(source, c.Player).ToList();
                    break;
                case "TributeOpponent":
                    if (HasSet(c, 1 - c.Player)) return null;
                    action.Targets = c.State.Cards.Where(x => x.Controller != c.Player && OnMonsterZone(x) && m_filter(c, x))
                        .Select(x => x.Ref).ToList();
                    action.Positions.Remove(CardPosition.FaceUpDefense);
                    action.Slots = action.Targets.SelectMany(x => FreeSlots(c, 1 - c.Player, x.InstanceId)).Distinct().OrderBy(x => x).ToList();
                    break;
                case "OpponentHasSet":
                    if (!HasSet(c, 1 - c.Player) || HasSet(c, c.Player)) return null;
                    action.Positions.Remove(CardPosition.FaceUpDefense);
                    action.Slots = FreeSlots(c, c.Player).ToList();
                    break;
                case "BanishPair":
                    var own = c.State.Cards.Where(x => x.Controller == c.Player && DuelEngine.OnField(x)
                        && DuelEngine.IsPublic(x)).ToArray();
                    var grave = c.State.Cards.Where(x => x.Owner == c.Player && x.Zone == DuelZone.Graveyard).ToArray();
                    if (!own.Any(x => grave.Any(y => IsPair(c, x, y)))) return null;
                    action.SelectionCards = own.Concat(grave).Select(x => x.Ref).ToList();
                    action.MinSelections = action.MaxSelections = 2;
                    action.Slots = c.Engine.GetSpecialSummonDestinations(source, c.Player).ToList();
                    break;
                case "OverlayHighest":
                    if (m_requireWindow && !c.Engine.HasEffect(EffectRecordKind.OpponentExtraSummonWindow, c.Player)) return null;
                    var cards = c.State.Cards.Where(x => x.Controller == c.Player && DuelEngine.OnField(x) && DuelEngine.IsPublic(x)
                        && c.Catalog.Get(x.DefinitionId).Kind == RuleCardKind.Monster && m_filter(c, x)).ToArray();
                    if (cards.Length == 0) return null;
                    int highest = cards.Max(x => x.CurrentAtk);
                    var choices = cards.Where(x => x.CurrentAtk == highest).ToArray();
                    action.SelectionCards = choices.Select(x => x.Ref).ToList();
                    action.MinSelections = action.MaxSelections = 1;
                    action.Slots = choices.Select(OverlaySlot).Distinct().ToList();
                    break;
            }
            return action.Slots.Count > 0 && action.SelectionCards.Count >= action.MinSelections ? action : null;
        }

        public IEnumerable<DuelAction> QueryActions(EffectContext c)
        {
            if (Build(c) is DuelAction action) yield return action;
        }

        // 提交时重新计算可选项。解放的怪兽和叠放素材还会影响具体哪些格子可用。
        public string Validate(EffectContext c, DuelCommand command)
        {
            var action = Build(c);
            if (action != null && action.Positions.Contains(command.Position) && action.Slots.Contains(command.Slot)
                && command.Cards.Length == action.MinSelections
                && command.Cards.All(id => action.SelectionCards.Any(x => x.InstanceId == id))
                && (m_op == "TributeOpponent" ? action.Targets.Any(x => x.InstanceId == command.TargetId)
                    && FreeSlots(c, 1 - c.Player, command.TargetId).Contains(command.Slot) : command.TargetId == 0)
                && (m_op != "OverlayHighest" || OverlaySlot(c.Card(command.Cards[0])) == command.Slot)
                && (m_op != "BanishPair" || IsPair(c, c.Card(command.Cards[0]), c.Card(command.Cards[1]))))
                return "";
            return m_op switch
            {
                "RevealHand" => "INVALID_ALTERNATIVE_PROCEDURE",
                "BanishPair" => "INVALID_LADY_MATERIALS",
                "OverlayHighest" => "INVALID_TYPHON_MATERIAL",
                _ => "INVALID_KAIJU_PROCEDURE"
            };
        }

        public void Execute(EffectContext c, DuelCommand command)
        {
            int controller = c.Player;
            if (m_once) c.State.UsedAbilities.Add(UsageKey(c), 1);
            switch (m_op)
            {
                case "RevealHand": c.Reveal(c.Card(command.Cards[0])); break;
                case "TributeOpponent":
                    controller = 1 - controller;
                    var tribute = c.Card(command.TargetId);
                    c.Engine.Move(tribute, DuelZone.Graveyard, tribute.Owner, cause: MoveCause.Tribute);
                    break;
                case "BanishPair":
                    foreach (int id in command.Cards) c.Move(c.Card(id), DuelZone.Banished);
                    break;
                case "OverlayHighest":
                    var material = c.Card(command.Cards[0]);
                    var names = material.Materials.Select(id => c.Card(id).DefinitionId).ToList();
                    names.Add(material.DefinitionId);
                    c.Engine.OverlayForSummon(material, c.Source);
                    if (m_lockSummons) c.Source.Counters[m_pending] = 1;
                    c.SpecialSummon(c.Source, controller, command.Slot, command.Position, method: SummonMethod.Xyz);
                    c.Source.SummonMaterialDefinitions = names;
                    return;
            }
            c.SpecialSummon(c.Source, controller, command.Slot, command.Position, method: SummonMethod.Procedure);
        }

        // 只有已确认的叠放召唤才会消耗本回合余下的通常召唤和特殊召唤机会。
        internal void AfterSummonConfirmed(EffectContext c)
        {
            if (!m_lockSummons || c.Source.SummonMethod != SummonMethod.Xyz || !c.Source.Counters.Remove(m_pending)) return;
            c.State.Players[c.Player].NormalSummonsThisTurn = 1;
            c.AddEffect(new DuelEffectRecord { Kind = EffectRecordKind.CannotSpecialSummon,
                Player = c.Player, ExpiresTurn = c.State.Turn });
        }
    }
}
