using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        // 菜单、导出校验和执行器共用词汇。Filter / ValueFrom 的组合参数由编译器校验。
        static readonly string[] s_subjects =
        {
            "OwnMonsters", "OpponentMonsters", "OwnMainMonsters", "OwnField", "OpponentField", "Field",
            "OwnDeck", "OwnHand", "OpponentHand", "OwnGraveyard", "OpponentGraveyard", "OwnBanished", "OwnExtraDeck",
            "OwnDeckOrGraveyard", "OwnHandOrGraveyard", "OwnGraveyardOrBanished", "OwnDeckOrExtra", "LinkedMonsters", "Source"
        };

        public static string[] Operations(string section) => section switch
        {
            "Kind" => new[] { "Activated", "Triggered", "Continuous" },
            "Zones" => Enum.GetNames(typeof(DuelZone)),
            "Trigger" => ExtraTriggers.Concat(HeroTriggers).Concat(BlueTriggers).Concat(SkyTriggers).Distinct().ToArray(),
            "Subject" => new[] { "Self", "Opponent", "Both", "Target", "Selected", "SelectedGroup", "StoredAndSelected", "ChainTop", "ChainSource", "BattleOpponent", "BattleTarget" }
                .Concat(s_subjects).Concat(BlueScopes).Concat(ExtraSubjects).Distinct().ToArray(),
            "Filter" => new[] { "Monster", "Spell", "Trap", "FieldSpell", "QuickPlay", "Fusion", "Dragon", "Tuner",
                "NonMonster", "Public", "Normal", "EffectMonster", "Targetable", "Affected", "CanSpecialSummon",
                "ExcludeOwnName", "ExcludeSource", "ExcludeSourceId", "CurrentNormal", "CurrentDragon", "CurrentLevel=7",
                "Monster;Level=8", "Set=8", "Attribute=16",
                "OnField", "OnMonsterZone", "NotNegated", "NotInOwnGraveNames", "CannotNormalSummon", "CurrentRace=1",
                "MaskChangeCandidate", "FaceUpOrGrave", "Link", "CurrentAttack>=3000", "CurrentAttack<=2500", "DeclaredName",
                "NormalBackrow", "HasSummonPermission", "OwnDeck", "InGraveyard", "CurrentName=89631139", "HasNamedMaterials",
                "AddFromDeckToHand;SpecialSummonFromDeck;SendDeckToGraveyard" }.Concat(BlueFilters).Concat(ExtraFilters).Distinct().ToArray(),
            "ValueFrom" => new[] { "Constant", "OwnAttributeCount", "OwnGraveSpellCount", "OwnGraveMonsterCount",
                "Count:OwnMonsters", "Count:OwnGraveyard:Set=8", "DestroyedOriginalAttack", "HalfDestroyedOriginalAttack", "TargetAttack",
                "MaterialCount", "ExtraFusionMaterials", "AllAttributeCount", "EventOriginalAttack", "SelectedLevel", "BattleOpponentAttack",
                "ChosenEventAttack", "TreatedAsNormal", "SourceSummoned", "ControllableTarget", "HasOpenMonsterSlot", "predator", "16;32",
                "SelectedAttack", "RecipientLevel", "HalfGroupAttack" },
            "Condition" => new[] { "Always", "Destroyed", "NotDestroyed", "Moved", "NotMoved", "Accepted", "Declined", "ResolveOnly", "Negated", "NegatedWithSetCost", "ControlTaken" },
            "Duration" => new[] { "Turn", "NextTurn", "UntilLeaves", "Calculation", "WhileSourcePresent", "OpponentEnd", "ResetOnNegate", "UntilLeavesOrNegated" },
            "Conditions" => new[] { "Exists", "Empty", "CountAtLeast", "CountAtMost", "ChainAny", "OwnTurn", "OpponentTurn",
                "MainPhase", "CanSendSelfToGrave", "LifeAtMost", "LastOpponentDeckToHand", "OutsideDraw" }
                .Concat(ExtraConditions).Concat(HeroConditions).Concat(BlueConditions).Concat(SkyConditions).Distinct().ToArray(),
            "Costs" => new[] { "Discard", "DiscardSelf", "BanishTopFaceDown", "BanishSelf", "BanishCost", "PayHalfLP", "PayLP", "ReleaseSelf" }
                .Concat(BlueCosts).Concat(HeroCosts).Concat(ExtraCosts).Concat(SkyCosts).Distinct().ToArray(),
            "Targets" => new[] { "Select" },
            "Actions" => new[] { "Draw", "RecoverLP", "Damage", "Destroy", "NegateEffect", "NegateActivation", "Select",
                "Reveal", "Shuffle", "ReturnToHand", "SendToGrave", "Banish", "Ask", "GrantEffect", "CopyEffect", "RemoveEffect" }
                .Concat(s_modifiers).Concat(s_playerEffects).Concat(ExtraOperations).Concat(BlueOperations)
                .Concat(HeroOperations).Concat(SkyOperations).Distinct().ToArray(),
            "Continuous" => s_modifiers.Concat(new[] { "BanishOpponentGraveyard", "SummonGroupLimit", "RecoverOnSpellActivated" })
                .Concat(BlueContinuous).ToArray(),
            _ => throw new ArgumentException("未知原子类别：" + section)
        };

        static Func<EffectContext, bool> CompileCondition(AtomNode node)
        {
            int value = node.Value;
            switch (node.Op)
            {
                case "Exists":
                case "Empty":
                case "CountAtLeast":
                case "CountAtMost":
                    var candidates = CompileSelector(node.Subject, node.Filter);
                    if (value < 0) throw new FormatException("卡牌数量不能是负数");
                    switch (node.Op)
                    {
                        case "Exists": return c => candidates(c).Any();
                        case "Empty": return c => !candidates(c).Any();
                        case "CountAtLeast": return c => candidates(c).Count() >= value;
                        default: return c => candidates(c).Count() <= value;
                    }
                case "OwnTurn": return c => c.State.TurnPlayer == c.Player;
                case "OpponentTurn": return c => c.State.TurnPlayer != c.Player;
                case "MainPhase": return c => c.State.Phase == DuelPhase.Main1 || c.State.Phase == DuelPhase.Main2;
                case "OutsideDraw": return c => c.State.Phase != DuelPhase.Draw;
                case "LastOpponentDeckToHand":
                    return c => c.State.LastCheckpointEvents.Any(f => f.Kind == DuelEventKind.Moved && f.From == DuelZone.Deck
                        && f.To == DuelZone.Hand && f.Player == 1 - c.Player);
                case "LifeAtMost":
                    bool self = IsSelf(node);
                    return c => c.State.Players[self ? c.Player : 1 - c.Player].LifePoints <= value;
                case "ChainAny":
                    var categories = node.Filter.Split(';').Select(Named<EffectCategories>)
                        .Aggregate(EffectCategories.None, (a, b) => a | b);
                    if (categories == EffectCategories.None) throw new FormatException("连锁类别不能为空");
                    return c => c.State.Chain.Count > 0 && (c.State.Chain[c.State.Chain.Count - 1].Categories & categories) != 0;
                case "CanSendSelfToGrave":
                    return c => !c.Engine.ApplicableEffects().Any(e => e.Kind == EffectRecordKind.BanishOpponentGraveyard
                        && (e.Player < 0 || e.Player == c.Source.Owner) && (e.Target.InstanceId == 0 || e.Target.Equals(c.SourceRef))
                        && c.Engine.IsAffectedBy(c.Source, e.Source));
                default:
                    if (BlueConditions.Contains(node.Op)) return CompileBlueCondition(node);
                    if (HeroConditions.Contains(node.Op)) return CompileHeroCondition(node);
                    if (SkyConditions.Contains(node.Op)) return CompileSkyCondition(node);
                    return CompileExtraCondition(node);
            }
        }

        static bool IsSelf(AtomNode n) => n.Subject switch
        {
            "Self" => true,
            "Opponent" => false,
            _ => throw new FormatException(n.Op + " 需要指定 Self 或 Opponent")
        };

        static Func<EffectContext, IEnumerable<DuelCardState>> CompileSelector(string subject, string filter)
        {
            Func<EffectContext, IEnumerable<DuelCardState>> source = subject switch
            {
                "Source" => c => new[] { c.Source },
                "OwnDeck" => c => c.Deck,
                "OwnMonsters" => c => HeroContinuousRule.Monsters(c, c.Player),
                "OpponentMonsters" => c => HeroContinuousRule.Monsters(c, 1 - c.Player),
                "OwnMainMonsters" => c => c.State.Cards.Where(x => x.Controller == c.Player && x.Zone == DuelZone.Monster),
                "OwnField" => c => c.State.Cards.Where(x => x.Controller == c.Player && DuelEngine.OnField(x)),
                "OpponentField" => c => c.State.Cards.Where(x => x.Controller != c.Player && DuelEngine.OnField(x)),
                "Field" => c => c.State.Cards.Where(DuelEngine.OnField),
                "OwnHand" => c => Owned(c, c.Player, DuelZone.Hand),
                "OpponentHand" => c => Owned(c, 1 - c.Player, DuelZone.Hand),
                "OwnGraveyard" => c => Owned(c, c.Player, DuelZone.Graveyard),
                "OpponentGraveyard" => c => Owned(c, 1 - c.Player, DuelZone.Graveyard),
                "OwnBanished" => c => Owned(c, c.Player, DuelZone.Banished),
                "OwnExtraDeck" => c => Owned(c, c.Player, DuelZone.ExtraDeck),
                "OwnDeckOrGraveyard" => c => Owned(c, c.Player, DuelZone.Deck, DuelZone.Graveyard),
                "OwnHandOrGraveyard" => c => Owned(c, c.Player, DuelZone.Hand, DuelZone.Graveyard),
                "OwnGraveyardOrBanished" => c => Owned(c, c.Player, DuelZone.Graveyard, DuelZone.Banished),
                "OwnDeckOrExtra" => c => Owned(c, c.Player, DuelZone.Deck, DuelZone.ExtraDeck),
                "LinkedMonsters" => c => c.Engine.LinkedMonsters(c.Source),
                _ when BlueScopes.Contains(subject) => CompileBlueScope(subject),
                _ when ExtraSubjects.Contains(subject) => CompileExtraSelector(subject),
                _ => throw new FormatException("未知卡牌选择范围：" + subject)
            };
            if (filter.Length == 0) return source;
            var include = CompileFilter(filter);
            return c => source(c).Where(x => include(c, x));
        }

        static IEnumerable<DuelCardState> Owned(EffectContext context, int player, DuelZone first, DuelZone? second = null) =>
            context.State.Cards.Where(x => x.Owner == player && (x.Zone == first || x.Zone == second));

        // 分号为 AND，竖线为 OR。禁止执行任意脚本，数值比较在卡库加载时编译。
        static Func<EffectContext, DuelCardState, bool> CompileFilter(string filter)
        {
            if (filter.Length == 0) return (c, x) => true;
            var groups = filter.Split('|').Select(group => group.Split(';').Select(CompileTerm).ToArray()).ToArray();
            return (c, x) => groups.Any(group => group.All(test => test(c, x)));
        }

        static Func<EffectContext, DuelCardState, bool> CompileTerm(string term)
        {
            switch (term)
            {
                case "ExcludeOwnName": return (c, x) => c.Catalog.Get(x.DefinitionId).OriginalNameId != c.Catalog.Get(c.Source.DefinitionId).OriginalNameId;
                case "ExcludeSource": return (c, x) => x.InstanceId != c.Source.InstanceId;
                case "ExcludeSourceId": return (c, x) => x.DefinitionId != c.Source.DefinitionId;
                case "Public": return (c, x) => DuelEngine.IsPublic(x);
                case "InGraveyard": return (c, x) => x.Zone == DuelZone.Graveyard;
                case "HasNamedMaterials": return (c, x) => NamedMaterials(c, x).Any();
                case "CurrentNormal": return (c, x) => x.CurrentNormal;
                case "CurrentDragon": return (c, x) => x.CurrentRace == 8192;
                case "OnField": return (c, x) => DuelEngine.OnField(x);
                case "OnMonsterZone": return (c, x) => x.Zone == DuelZone.Monster || x.Zone == DuelZone.ExtraMonster;
                case "NotNegated": return (c, x) => !x.Negated;
                case "CannotNormalSummon": return (c, x) => !c.Catalog.Get(x.DefinitionId).CanNormalSummon;
                case "MaskChangeCandidate": return (c, x) => MaskedChoices(c, x.CurrentAttribute).Any();
                case "NotInOwnGraveNames": return (c, x) => !Owned(c, c.Player, DuelZone.Graveyard)
                    .Any(g => c.Catalog.Get(g.DefinitionId).OriginalNameId == c.Catalog.Get(x.DefinitionId).OriginalNameId);
                case "EffectMonster": return (c, x) => !x.CurrentNormal && c.Catalog.Get(x.DefinitionId).Kind == RuleCardKind.Monster;
                case "Targetable": return (c, x) => c.CanTarget(x);
                case "Affected": return (c, x) => c.IsAffected(x);
                case "CanSpecialSummon": return (c, x) => c.CanSpecialSummon(x, c.Player);
                default:
                    if (IsExtraTerm(term)) return CompileExtraTerm(term);
                    if (IsSkyTerm(term)) return CompileSkyTerm(term);
                    if (IsBlueFilter(term)) return CompileBlueFilter(term);
                    if (term.StartsWith("CurrentRace=", StringComparison.Ordinal)
                        && int.TryParse(term.Substring(12), NumberStyles.None, CultureInfo.InvariantCulture, out var race))
                        return (c, x) => x.CurrentRace == race;
                    if (term.StartsWith("CurrentLevel=", StringComparison.Ordinal)
                        && int.TryParse(term.Substring(13), NumberStyles.None, CultureInfo.InvariantCulture, out var level))
                        return (c, x) => x.CurrentLevel == level;
                    var test = Printed(term);
                    return (c, x) => test(c.Catalog.Get(x.DefinitionId));
            }
        }

        static Func<CardDefinition, bool> Printed(string term)
        {
            switch (term)
            {
                case "Monster": return x => x.Kind == RuleCardKind.Monster;
                case "NonMonster": return x => x.Kind != RuleCardKind.Monster;
                case "Spell": return x => x.Kind == RuleCardKind.Spell;
                case "Trap": return x => x.Kind == RuleCardKind.Trap;
                case "FieldSpell": return x => x.Kind == RuleCardKind.Spell && x.SpellTrapType == RuleSpellTrapType.Field;
                case "QuickPlay": return x => x.Kind == RuleCardKind.Spell && x.SpellTrapType == RuleSpellTrapType.QuickPlay;
                case "Fusion": return x => x.MonsterType == RuleMonsterType.Fusion;
                case "Dragon": return x => x.Race == 8192;
                case "Tuner": return x => x.IsTuner;
                case "Normal": return x => x.IsNormal;
            }
            int pos = term.IndexOf('=');
            if (pos <= 0) throw new FormatException("未知筛选条件：" + term);
            string right = term.Substring(pos + 1);
            if (!int.TryParse(right, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                throw new FormatException("筛选值必须为整数：" + term);
            char sign = term[pos - 1];
            bool Compare(int v) => sign == '>' ? v >= value : sign == '<' ? v <= value : v == value;
            string key = term.Substring(0, sign == '>' || sign == '<' ? pos - 1 : pos);
            switch (key)
            {
                case "Level": return x => Compare(x.Level);
                case "Attack": return x => Compare(x.Attack);
                case "Defense": return x => x.Defense.HasValue && Compare(x.Defense.Value);
                case "Race" when key.Length == pos: return x => x.Race == value;
                case "Attribute" when key.Length == pos: return x => x.Attribute == value;
                case "Set" when key.Length == pos: return x => x.BelongsTo(value);
                case "Id" when key.Length == pos: return x => x.CardId == right;
                case "OriginalNameId" when key.Length == pos: return x => x.OriginalNameId == right;
                default: throw new FormatException("未知筛选条件：" + term);
            }
        }
    }
}
