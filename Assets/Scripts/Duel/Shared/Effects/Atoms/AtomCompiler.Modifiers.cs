using System;
using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        static readonly string[] s_playerEffects = { "DrawOnOpponentSpecialSummon", "EndShuffleHand", "PreventDeckToHand" };

        static AtomStep CompilePlayerEffect(AtomNode node)
        {
            var kind = Named<EffectRecordKind>(node.Op);
            if (node.Duration != "Turn" || node.Subject != "Both" && node.Subject != "Self" && node.Subject != "Opponent")
                throw new FormatException(node.Op + " 必须指定玩家与回合期限");
            int amount = node.Value;
            string subject = node.Subject;
            return new AtomStep { Execute = (c, link) =>
            {
                c.AddEffect(new DuelEffectRecord { Kind = kind, ExpiresTurn = c.State.Turn, Value = amount,
                    Player = subject == "Both" ? -1 : subject == "Self" ? c.Player : 1 - c.Player });
                return true;
            }};
        }
        static readonly string[] s_modifiers =
        {
            "AddAttack", "AddDefense", "SetAttack", "SetDefense", "SetLevel", "SetAttribute",
            "BattleIndestructible", "EffectIndestructible", "Untargetable", "Unaffected", "DirectAttack",
            "Piercing", "ExtraAttacks", "ExtraMonsterAttacks", "TargetNegate", "CannotAttack",
            "CannotDirectAttack", "CannotActivateCard", "CannotBeMaterial", "CannotUseAsXyzMaterial", "CannotUseAsLinkMaterial"
        };

        static Func<EffectContext, DuelChainLink, int> CompileValue(AtomNode node)
        {
            int scale = node.Value;
            if (node.ValueFrom.StartsWith("Count:", StringComparison.Ordinal))
            {
                string[] parts = node.ValueFrom.Split(':');
                if (parts.Length > 3) throw new FormatException("计数表达式无效：" + node.ValueFrom);
                var select = CompileSelector(parts[1], parts.Length == 2 ? "" : parts[2]);
                return (c, link) => checked(scale * select(c).Count());
            }
            switch (node.ValueFrom)
            {
                case "":
                case "Constant": return (c, link) => scale;
                case "OwnAttributeCount":
                    return (c, link) => checked(scale * HeroContinuousRule.AttributeCount(HeroContinuousRule.Monsters(c, c.Player)));
                case "AllAttributeCount":
                    return (c, link) => checked(scale * HeroContinuousRule.AttributeCount(
                        HeroContinuousRule.Monsters(c, 0).Concat(HeroContinuousRule.Monsters(c, 1))));
                case "EventOriginalAttack":
                    return (c, link) => checked(scale * Math.Max(0, c.Catalog.Get(link.TriggerEvent.DefinitionId).Attack));
                case "BattleOpponentAttack":
                    return (c, link) => BattleOpponent(c, link.TriggerEvent) is DuelCardState opponent
                        ? checked(scale * opponent.CurrentAtk) : 0;
                case "ChosenEventAttack": return (c, link) => checked(scale * link.Values["atom.eventAttack"]);
                case "SelectedAttack":
                    return (c, link) => checked(scale * c.State.Cards.Where(x =>
                        x.InstanceId == link.Values["atom.selected"] && x.Generation == link.Values["atom.generation"]).Sum(x => x.CurrentAtk));
                case "OwnGraveSpellCount": return (c, link) => checked(scale * SkyFlow.GraveSpells(c));
                case "MaterialCount": return (c, link) => checked(scale * c.Source.SummonMaterialDefinitions.Count);
                case "ExtraFusionMaterials": return (c, link) => checked(scale * Math.Max(0,
                    c.Source.SummonMaterialDefinitions.Count(id => c.Catalog.Get(id).MonsterType == RuleMonsterType.Fusion) - 1));
                case "OwnGraveMonsterCount":
                    return (c, link) => checked(scale * Owned(c, c.Player, DuelZone.Graveyard)
                        .Count(x => c.Catalog.Get(x.DefinitionId).Kind == RuleCardKind.Monster));
                case "DestroyedOriginalAttack": return (c, link) => checked(scale * link.Values["atom.originalAttack"]);
                case "HalfDestroyedOriginalAttack": return (c, link) => checked(scale * link.Values["atom.originalAttack"] / 2);
                case "TargetAttack":
                    return (c, link) => checked(scale * c.State.Cards.Where(x => link.Targets.Contains(x.Ref)).Sum(x => x.CurrentAtk));
                default: throw new FormatException("未知数值来源：" + node.ValueFrom);
            }
        }

        static AtomStep CompileModifier(AtomNode node)
        {
            if (!s_modifiers.Contains(node.Op)) throw new FormatException("未知结算行为：" + node.Op);
            var kind = Named<EffectRecordKind>(node.Op);
            var targets = ResolveTargets(node);
            bool half = node.ValueFrom == "HalfGroupAttack";
            var value = half ? CompileValue(new AtomNode()) : CompileValue(node);
            Func<EffectContext, int> expiry = node.Duration switch
            {
                "Turn" => c => c.State.Turn,
                "ResetOnNegate" => c => c.State.Turn,
                "UntilLeavesOrNegated" => c => 0,
                "NextTurn" => c => c.State.Turn + 1,
                "OpponentEnd" => c => c.State.Turn + (c.State.TurnPlayer == c.Player ? 1 : 0),
                "UntilLeaves" => c => 0,
                "WhileSourcePresent" => c => 0,
                "Calculation" => c => c.State.Turn,
                _ => throw new FormatException("缺少或未知的修正期限：" + node.Duration)
            };
            bool calculation = node.Duration == "Calculation";
            bool requiresSource = node.Duration == "WhileSourcePresent";
            bool reset = node.Duration == "ResetOnNegate" || node.Duration == "UntilLeavesOrNegated";
            return new AtomStep { Execute = (c, link) =>
            {
                int amount = value(c, link);
                // AddEffect 会刷新属性，先固定整批对象，避免影响后续候选。
                foreach (var target in targets(c, link).Where(c.IsAffected).ToArray())
                    c.AddEffect(new DuelEffectRecord { Kind = kind, Target = target.Ref,
                        Value = half ? (link.Values["atom.group.atk." + target.InstanceId] + 1) / 2 : amount,
                        ExpiresTurn = expiry(c), RequiresSource = requiresSource, CalculationOnly = calculation, ResetIfSourceNegated = reset });
                return true;
            }};
        }

        public static ICardContinuousRule CompileContinuous(string cardId, AtomProgram program)
        {
            var zones = ValidateHeader(cardId, program);
            if (program.Kind != "Continuous" || program.Limit != 0 || program.Costs.Length != 0
                || program.Targets.Length != 0 || program.DamageStep)
                throw new FormatException(program.Id + " 永续规则不能设置代价、取对象或发动限制");
            // 永续收集期间再次查询 ApplicableEffects 会递归进入本规则，编译时禁止循环依赖。
            foreach (var node in program.Conditions.Concat(program.Actions))
            {
                if (node.Op == "CanSendSelfToGrave" || node.Op == "ChainAny" || node.Op == "CanAddToHand"
                    || node.Op == "SummonZoneAfterTribute" || node.Op == "HasSummonZone" || node.Condition.Length != 0
                    || node.Duration.Length != 0 || node.ValueFrom.Contains("DestroyedOriginalAttack")
                    || node.ValueFrom == "BattleOpponentAttack" || node.ValueFrom == "ChosenEventAttack"
                    || node.ValueFrom == "TargetAttack" || node.ValueFrom == "SelectedAttack" || node.ValueFrom == "EventOriginalAttack" || node.Subject == "Target"
                    || node.Subject == "Selected" || node.Subject == "BattleOpponent" || node.Subject == "StoredAndSelected"
                    || new[] { "Targetable", "Affected", "CanSpecialSummon", "MaskChangeCandidate", "CanChangeControl", "HasSummonPermission" }
                        .Any(term => node.Filter.Contains(term) || node.ValueFrom.Contains(term)))
                    throw new FormatException(program.Id + " 永续规则不能读取连锁结果、发动对象或递归查询适用效果");
            }
            var conditions = program.Conditions.Select(CompileCondition).ToArray();
            var actions = program.Actions.Select(CompileCollection).ToArray();
            bool nameInAllPositions = program.Actions.All(n => n.Op == "SetName");
            bool intrinsicNormal = program.Actions.All(n => n.Op == "TreatAsNormal");
            return new ContinuousProgram(program.Id, (c, output) =>
            {
                if (!zones.Contains(c.Source.Zone) || c.Source.Negated && !intrinsicNormal ||
                    (!nameInAllPositions && DuelEngine.OnField(c.Source) && !DuelEngine.IsPublic(c.Source))) return;
                if (conditions.All(test => test(c)))
                    foreach (var action in actions) action(c, output);
            });
        }

        static Action<EffectContext, IList<DuelEffectRecord>> CompileCollection(AtomNode node)
        {
            if (BlueContinuous.Contains(node.Op)) return CompileBlueCollection(node);
            if (!Operations("Continuous").Contains(node.Op))
                throw new FormatException("未知永续修正：" + node.Op);
            var kind = Named<EffectRecordKind>(node.Op);
            bool recipientLevel = node.ValueFrom == "RecipientLevel";
            int multiplier = node.Value;
            var value = recipientLevel ? CompileValue(new AtomNode()) : CompileValue(node);
            if (kind == EffectRecordKind.RecoverOnSpellActivated)
            {
                if (node.Subject != "Self" || node.Value <= 0 || !node.Filter.StartsWith("Set=", StringComparison.Ordinal)
                    || !int.TryParse(node.Filter.Substring(4), out int set) || set <= 0)
                    throw new FormatException("回复需要 Self，指定系列和回复量");
                return (c, output) => output.Add(new DuelEffectRecord { Kind = kind, Value = value(c, null),
                    Source = c.SourceRef, RequiresSource = true, Player = c.Player, SetCode = set });
            }
            if (kind == EffectRecordKind.SummonGroupLimit)
            {
                if (node.Subject != "Both" || node.Value < 1) throw new FormatException("召唤数量限制需指定双方且上限为正整数");
                return (c, output) => output.Add(new DuelEffectRecord { Kind = kind, Value = value(c, null) });
            }
            if (kind == EffectRecordKind.BanishOpponentGraveyard)
            {
                if (node.Subject != "Opponent") throw new FormatException("送墓改为除外只支持对方");
                return (c, output) => output.Add(new DuelEffectRecord
                    { Kind = kind, Player = 1 - c.Player, Source = c.SourceRef, RequiresSource = true });
            }
            var targets = CompileSelector(node.Subject, node.Filter);
            return (c, output) =>
            {
                int amount = value(c, null);
                foreach (var target in targets(c))
                    output.Add(new DuelEffectRecord { Kind = kind, Player = target.Controller,
                        Source = c.SourceRef, Target = target.Ref, RequiresSource = true,
                        Value = recipientLevel ? checked(target.CurrentLevel * multiplier) : amount });
            };
        }
    }
}
