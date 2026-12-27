using System;
using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    /// <summary>
    /// 卡库装配时将原子编成无对局状态的规则。判断只读 EffectContext；
    /// 已支付的代价、发动目标、可恢复步骤全部归属 DuelChainLink。
    /// </summary>
    public static partial class AtomCompiler
    {
        // Execute 返回 false 表示正在等待已有的 DuelDecision，下一次仍从相同步骤继续。
        sealed class AtomStep
        {
            public EffectCategories Categories;
            public Func<EffectContext, bool> CanActivate = c => true;
            public Func<EffectContext, DuelChainLink, bool> Execute;
        }

        public static void Validate(string cardId, AtomProgram program)
        {
            if (program.Kind == "Continuous") CompileContinuous(cardId, program);
            else CompileAbility(cardId, program);
        }

        static DuelZone[] ValidateHeader(string cardId, AtomProgram program)
        {
            string prefix = cardId + ".";
            if (!program.Id.StartsWith(prefix, StringComparison.Ordinal) ||
                !int.TryParse(program.Id.Substring(prefix.Length), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out int number)
                || number == 0 && program.Kind != "Activated")
                throw new FormatException("效果编号需以卡号为前缀，序号 0 仅用于卡片发动：" + program.Id);
            if (program.Actions.Length == 0 || program.Zones.Length == 0)
                throw new FormatException(program.Id + " 必须指定来源区域和执行步骤");
            if (program.Limit < 0 || (program.Limit == 0 && (program.RefundOnNegate || program.UsageKey.Length != 0)))
                throw new FormatException(program.Id + " 限次配置无效");
            if (program.Kind != "Triggered" && (program.Trigger.Length != 0 || program.OptionalWhen || program.Mandatory))
                throw new FormatException(program.Id + " 非诱发能力含诱发字段");
            return program.Zones.Select(z => Named<DuelZone>(z)).ToArray();
        }

        static T Named<T>(string name) where T : struct, Enum
        {
            if (Enum.TryParse<T>(name, out var value) && Enum.IsDefined(typeof(T), value)
                && value.ToString() == name) return value;
            throw new FormatException("未知 " + typeof(T).Name + "：" + name);
        }

        public static IAbilityHandler CompileAbility(string cardId, AtomProgram program) =>
            CompileBoundAbility(cardId, program, ValidateHeader(cardId, program));

        static IAbilityHandler CompileBoundAbility(string cardId, AtomProgram program, DuelZone[] zones)
        {
            if (program.Kind != "Activated" && program.Kind != "Triggered")
                throw new FormatException("非法发动类型：" + program.Kind);
            if (program.Speed < 1 || program.Speed > 3 || program.Targets.Length > 1)
                throw new FormatException(program.Id + " 速度或发动目标数量无效");
            var plan = new ActivationPlan(cardId, program, zones);
            if (IsSpecial(program)) return SpecialHandler(plan, program);
            if (program.Costs.Any(n => n.Op == "SelectEquips")) return new EquipmentTargetsHandler(plan);
            if (program.Kind == "Triggered")
            {
                var trigger = CompileEvent(program);
                if (SkyPhases.Contains(program.Trigger)) return new EndPhaseInstanceHandler(plan, trigger, program.Trigger);
                if (program.Trigger == "EndOnField") return new OnFieldEndHandler(plan, trigger);
                if (program.UsageKey == "$instance") return new InstanceTriggerHandler(plan, trigger);
                return program.Limit == 0 ? new TriggerHandler(plan, trigger) : new LimitedTriggerHandler(plan, trigger);
            }
            if (program.UsageKey == "$instance") return new InstanceHandler(plan);
            return program.Limit == 0 ? new Handler(plan) : new LimitedHandler(plan);
        }

        static Func<EffectContext,DuelEvent,bool> CompileEvent(AtomProgram program) =>
            HeroTriggers.Contains(program.Trigger) ? CompileHeroTrigger(program)
            : BlueTriggers.Contains(program.Trigger) ? CompileBlueTrigger(program)
            : SkyTriggers.Contains(program.Trigger) ? CompileSkyTrigger(program)
            : CompileTrigger(program);

        sealed class ActivationPlan
        {
            internal readonly string CardId, Id, UsageKey, Trigger;
            internal readonly int Speed, Limit;
            internal readonly bool Refund, DamageStep, Mandatory, OptionalWhen;
            internal readonly DuelZone[] Zones;
            internal readonly Func<EffectContext, bool>[] Conditions;
            internal readonly IActivationCost[] Costs;
            internal readonly Func<EffectContext, IEnumerable<DuelCardState>> Targets;
            internal readonly bool RequiresTarget;
            internal readonly AtomStep[] Steps;
            internal readonly EffectCategories Categories;
            internal readonly long DeckRequired, OpponentDeckRequired;
            internal readonly int MinCosts, MaxCosts;
            internal readonly int CostSet;
            internal readonly bool Responds;

            internal ActivationPlan(string cardId, AtomProgram p, DuelZone[] zones)
            {
                CardId = cardId; Id = p.Id; Speed = p.Speed; Zones = zones; Trigger = p.Trigger;
                Limit = p.Limit; Refund = p.RefundOnNegate; DamageStep = p.DamageStep;
                Mandatory = p.Mandatory; OptionalWhen = p.OptionalWhen;
                UsageKey = p.UsageKey == "$instance" ? Id.Split('@')[0] : p.UsageKey.Length == 0 ? Id : p.UsageKey;
                Conditions = p.Conditions.Select(CompileCondition).ToArray();
                Costs = p.Costs.Select(CompileCost).ToArray();
                if (p.Costs.GroupBy(n => n.Op).Any(group => group.Count() > 1)
                    || Costs.Count(x => x.MaxCosts > 0) > 1 || p.Costs.Count(n => n.Op == "DiscardSelf"
                        || n.Op == "BanishSelf" || n.Op == "ReleaseSelf") > 1
                    || p.Costs.Count(n => n.Op == "PayLP" || n.Op == "PayHalfLP" || n.Op == "PayHalfRoundUp") > 1)
                    throw new FormatException(Id + " 代价重复或要求多组选择");
                MinCosts = Costs.Sum(x => x.MinCosts);
                MaxCosts = Costs.Sum(x => x.MaxCosts);
                RequiresTarget = p.Targets.Length == 1;
                if (RequiresTarget)
                {
                    var target = p.Targets[0];
                    if (target.Op != "Select" || target.Value < 0 || target.Value > 1)
                        throw new FormatException(Id + " 发动时只支持选择一个对象");
                    var candidates = CompileSelector(target.Subject, target.Filter);
                    Targets = c => candidates(c).Where(c.CanTarget);
                }
                else Targets = c => Array.Empty<DuelCardState>();
                Responds = p.Conditions.Any(n => n.Op == "ChainAny" || n.Op == "ChainResponse"
                    || n.Op == "OpposingChain" || n.Op == "MonsterOrCardChain" || n.Op == "ChainMonsterAttackAtLeast");
                if (!Responds && p.Actions.Any(n => n.Op == "NegateEffect" || n.Op == "NegateActivation"
                    || n.Op == "DestroyRespondedSource" || n.Op == "RewriteChainToDestroy"))
                    throw new FormatException(Id + " 无效链节需要指定连锁类别条件");
                ValidateFlow(p);
                var sets = p.Actions.Where(a => a.Condition == "NegatedWithSetCost").Select(a => a.Value).Distinct().ToArray();
                if (sets.Length > 1 || (sets.Length > 0 && MinCosts == 0))
                    throw new FormatException(Id + " 代价系列条件需指定同一系列并选择代价");
                CostSet = sets.SingleOrDefault();
                Steps = p.Actions.Select(CompileStep).ToArray();
                Categories = Steps.Aggregate(EffectCategories.None, (flags, step) => flags | step.Categories);
                if (p.Actions.Any(n => n.Op == "Select" && n.Subject == "OwnDeck") &&
                    p.Actions.Any(n => n.Op == "SendToGrave" && n.Subject == "Selected"))
                    Categories |= EffectCategories.SendDeckToGraveyard;
                // 抽卡和从牌库顶部支付的代价共用同一份牌库。可选抽卡不作为发动要求。
                long Draws(string subject) => p.Actions.Where(n => n.Op == "Draw" && n.Subject == subject
                    && (n.Condition.Length == 0 || n.Condition == "Always")).Sum(n => (long)n.Value);
                DeckRequired = Costs.Sum(x => (long)x.DeckCardsConsumed) + Draws("Self");
                OpponentDeckRequired = Draws("Opponent");
            }

            // 不允许没有生产者的读操作。分支中的结果仅在相同条件的后续步骤可用。
            void ValidateFlow(AtomProgram program)
            {
                const string unavailable = "#";
                string selection = unavailable;
                bool asked = false, destroyed = false, moved = false, stored = false;
                bool summoned = false, remembered = false;
                bool negated = false, tributed = false, control = false, eventAttack = false;
                bool declared = program.Costs.Any(n => n.Op == "DeclareName");
                bool inspected = false, lastMoved = false;
                bool group = false, excavated = false;
                string returned = "";
                foreach (var n in program.Actions)
                {
                    string guard = n.Condition == "Always" ? "" : n.Condition;
                    if ((n.Op == "CannotSummonName" || n.Op == "CannotActivateName" || n.Op == "NameNegate"
                        || n.Filter == "DeclaredName") && !declared)
                        throw new FormatException(Id + " 需要发动时先宣言一个卡名");
                    if ((n.Op == "CopyMovedStats" || n.Op == "NegateMovedName") && !lastMoved)
                        throw new FormatException(Id + " 需要先成功移动一张卡");
                    if (n.Op == "CompareHandAttack" && !inspected)
                        throw new FormatException(Id + " 需要先确认手牌");
                    if (n.Op == "SendWhenExcavated" && !excavated)
                        throw new FormatException(Id + " 需要先翻开卡组中的卡");
                    if (n.Op == "SummonDifferent" && returned != "ReturnForExchange"
                        || n.Op == "SummonPrepared" && returned != "ReturnFusionMaterials")
                        throw new FormatException(Id + " 尚未准备特殊召唤所需的回收对象");
                    if (n.Op == "SelectByCostCount" && !program.Costs.Any(x => x.Op == "SendAndBlockResponses"))
                        throw new FormatException(Id + " 按代价数量选择前必须支付送墓代价");
                    if (n.Subject == "SelectedGroup" && !group)
                        throw new FormatException(Id + " 需要先选择一组目标");
                    if (n.ValueFrom == "HalfGroupAttack" && n.Subject != "SelectedGroup")
                        throw new FormatException(Id + " 缺少组选卡时的攻击力");
                    if (!RequiresTarget && (n.Subject == "Target" || n.ValueFrom == "TargetAttack")
                        && !program.Costs.Any(cost => cost.Op == "SelectEquips" || cost.Op == "SelectTargetPairs"))
                        throw new FormatException(Id + " 引用未声明的发动对象");
                    if (n.Subject == "ChainSource" && !Responds)
                        throw new FormatException(Id + " 引用未锁定的连锁来源");
                    if ((guard == "Negated" || guard == "NegatedWithSetCost") && !negated)
                        throw new FormatException(Id + " 尚未执行无效处理");
                    if (guard == "ControlTaken" && !control)
                        throw new FormatException(Id + " 尚未尝试取得控制权");
                    if (n.Op == "DestroyByTributeCount" && !tributed)
                        throw new FormatException(Id + " 尚未解放作为破坏数量的怪兽");
                    if (n.Op == "ChooseEventAttack" && program.Trigger != "OwnOtherXyzDestroyed")
                        throw new FormatException(Id + " 需要己方超量怪兽被破坏的事件");
                    if (n.ValueFrom == "ChosenEventAttack" && !eventAttack)
                        throw new FormatException(Id + " 尚未选择事件攻击力");
                    if (n.ValueFrom == "BattleOpponentAttack" && program.Trigger != "SelfBattleCalculation")
                        throw new FormatException(Id + " 需要伤害计算时点");
                    if ((n.Subject == "Selected" || n.Subject == "StoredAndSelected" || n.Op == "StoreSelection" || n.Op == "SwapSelection"
                        || n.Op == "BonusByAttributes" || n.Op == "RecoverOrSummon"
                        || n.Op == "SelectDistinct" || n.ValueFrom == "SelectedLevel" || n.ValueFrom == "SelectedAttack")
                        && selection != "" && selection != guard)
                        throw new FormatException(Id + " 引用未执行的结算选择");
                    if (!stored && (n.Op == "SwapSelection" || n.Op == "SelectDistinct" || n.Subject == "StoredAndSelected"))
                        throw new FormatException(Id + " 尚未保存选卡结果");
                    if (n.Op == "SearchDifferentName" && !program.Costs.Any(cost => cost.Op == "ReleaseFromField"))
                        throw new FormatException(Id + " 需先记录作为代价解放的怪兽名称");
                    if (n.Op == "SelectIfWasOnField" && !remembered)
                        throw new FormatException(Id + " 需先记录除外前的卡片位置");
                    if (n.Op == "OptionalSendMatching" && !summoned)
                        throw new FormatException(Id + " 需先选择并特殊召唤怪兽");
                    if (n.Subject == "BattleOpponent" && program.Trigger != "SelfBattledAfterCalculation"
                        && program.Trigger != "SelfDamageStart" && program.Trigger != "AttackingMonsterDamageStart")
                        throw new FormatException(Id + " 需要战斗诱发上下文");
                    if (n.ValueFrom == "EventOriginalAttack" && program.Trigger != "DestroyedInBattleBySelf")
                        throw new FormatException(Id + " 需要战斗破坏事件");
                    if (n.Op == "BanishBattleTarget" && program.Trigger != "SelfAttackedDamageEnd")
                        throw new FormatException(Id + " 需要战斗诱发上下文");
                    if (!asked && (guard == "Accepted" || guard == "Declined"))
                        throw new FormatException(Id + " 尚未询问玩家");
                    if (!destroyed && (guard == "Destroyed" || guard == "NotDestroyed"
                        || n.ValueFrom == "DestroyedOriginalAttack" || n.ValueFrom == "HalfDestroyedOriginalAttack"))
                        throw new FormatException(Id + " 尚未处理破坏");
                    if (!moved && (guard == "Moved" || guard == "NotMoved"))
                        throw new FormatException(Id + " 尚未处理移区");
                    switch (n.Op)
                    {
                        case "InspectHand": inspected = guard == ""; break;
                        case "Excavate": excavated = guard == ""; break;
                        case "SelectByCostCount": group = guard == ""; break;
                        case "NegateActivation":
                        case "NegateEffect": negated = guard == ""; break;
                        case "TakeControl": control = guard == ""; break;
                        case "TributeAny": tributed = guard == ""; break;
                        case "ChooseEventAttack": eventAttack = guard == ""; break;
                        case "StoreSelection": stored = guard == ""; break;
                        case "BanishRememberField": remembered = guard == ""; break;
                        case "SpecialSummonChoice":
                        case "SummonExtraZone":
                        case "SummonDefenseChoice": summoned = true; selection = guard; break;
                        case "SelectDistinct":
                        case "SelectIfWasOnField":
                        case "Select": selection = guard; break;
                        case "Ask":
                        case "AskIfCount":
                            asked = guard == "" || n.Op == "AskIfCount";
                            if (selection == "Accepted" || selection == "Declined") selection = unavailable;
                            break;
                        case "Destroy":
                            destroyed = guard == "";
                            if (selection == "Destroyed" || selection == "NotDestroyed") selection = unavailable;
                            break;
                        case "SendToGrave":
                        case "ReturnToHand":
                        case "Banish":
                        case "SummonSourceToOpponent":
                        case "SummonPair":
                        case "ReturnGroup":
                        case "ReturnForExchange":
                        case "ReturnFusionMaterials":
                            returned = n.Op;
                            lastMoved = n.Op == "SendToGrave" || n.Op == "Banish" || n.Op == "ReturnToHand";
                            moved = guard == "" || guard == "Moved";
                            if (selection == "Moved" || selection == "NotMoved") selection = unavailable;
                            break;
                        case "SendChoiceToGrave":
                        case "SearchToHand":
                            lastMoved = false;
                            returned = n.Op;
                            moved = guard == "" || guard == "ResolveOnly" || guard == "Moved";
                            if (selection == "Moved" || selection == "NotMoved") selection = unavailable;
                            break;
                    }
                }
            }
        }

        // 委托由定义共享。仅需要诱发/限次的能力才实现相应策略接口，避免影响普通发动窗口和使用记录。
        class Handler : IAbilityHandler, IActivationSourcePolicy, IActivationTargetRequirement,
            IActivationTargetSelection, IActivationCostSelection, IEffectCategoryProvider, IDamageStepAbility
        {
            protected readonly ActivationPlan Plan;
            public Handler(ActivationPlan plan) => Plan = plan;
            public string CardId => Plan.CardId;
            public string AbilityId => Plan.Id;
            public int Speed => Plan.Speed;
            public EffectCategories Categories => Plan.Categories;
            public bool RequiresTarget => Plan.RequiresTarget;
            public int MinCosts => Plan.MinCosts;
            public int MaxCosts => Plan.MaxCosts;
            public bool AllowsDamageStep(BattleStep step) => Plan.DamageStep && Plan.Trigger switch
            {
                _ when Plan.Costs.Any(cost => cost is ResponseCost) => step == BattleStep.DamageStart || step == BattleStep.BeforeCalculation,
                "SelfAttackedDamageEnd" => step == BattleStep.DamageEnd,
                "SelfBattleCalculation" => step == BattleStep.Calculation,
                _ => true
            };
            public bool AllowsSource(EffectContext c) => Plan.Zones.Contains(c.Source.Zone)
                && (c.Source.Zone != DuelZone.Monster && c.Source.Zone != DuelZone.ExtraMonster || DuelEngine.IsPublic(c.Source));
            public IEnumerable<DuelCardState> TargetCandidates(EffectContext c) => Plan.Targets(c);
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) => Plan.Costs.SelectMany(x => x.CostCandidates(c));

            public bool CanActivate(EffectContext c) => AllowsSource(c)
                && Plan.Conditions.All(test => test(c))
                && c.State.Players[c.Player].Deck.Count >= Plan.DeckRequired
                && c.State.Players[1 - c.Player].Deck.Count >= Plan.OpponentDeckRequired
                && Plan.Costs.All(cost => cost.CanPay(c))
                && (!RequiresTarget || Plan.Targets(c).Any())
                && Plan.Steps.All(step => step.CanActivate(c));

            public string ValidateActivation(EffectContext c, DuelCommand command)
            {
                if (!RequiresTarget && command.TargetId != 0) return "NO_ACTIVATION_TARGET";
                if (MaxCosts == 0 && command.Cards.Length != 0) return "NO_ACTIVATION_COST";
                foreach (var cost in Plan.Costs)
                {
                    if (cost.MaxCosts == 0) continue;
                    string error = cost.Validate(c, command);
                    if (error.Length != 0) return error;
                }
                return "";
            }

            public void PayCost(EffectContext c, DuelCommand command, DuelChainLink link)
            {
                if (Plan.Responds) link.Values["responded-link"] = c.State.Chain[c.State.Chain.Count - 1].Number;
                if (Plan.CostSet != 0)
                    link.Values["atom.costSet"] = command.Cards.Any(id => c.Catalog.Get(c.Card(id).DefinitionId)
                        .BelongsTo(Plan.CostSet)) ? 1 : 0;
                foreach (var cost in Plan.Costs) cost.Pay(c, command, link);
            }

            public void Resolve(EffectContext c, DuelChainLink link)
            {
                while (link.Step < Plan.Steps.Length && !c.State.Finished)
                {
                    if (!Plan.Steps[link.Step].Execute(c, link)) return;
                    link.Step++;
                    if (c.State.PendingDecision != null) return;
                }
            }
        }

        class LimitedHandler : Handler, IActivationUsageLimit
        {
            public LimitedHandler(ActivationPlan plan) : base(plan) { }
            public int Limit => Plan.Limit;
            public string UsageKey => Plan.UsageKey;
            public bool CountNegatedActivation => !Plan.Refund;
        }

        class TriggerHandler : Handler, ITriggeredAbility
        {
            readonly Func<EffectContext, DuelEvent, bool> m_matches;
            public TriggerHandler(ActivationPlan plan, Func<EffectContext, DuelEvent, bool> matches)
                : base(plan) => m_matches = matches;
            public bool Mandatory => Plan.Mandatory;
            public bool OptionalWhen => Plan.OptionalWhen;
            public bool IsTriggered(EffectContext c, DuelEvent fact) => m_matches(c, fact);
        }

        class LimitedTriggerHandler : TriggerHandler, IActivationUsageLimit
        {
            public LimitedTriggerHandler(ActivationPlan plan, Func<EffectContext, DuelEvent, bool> matches)
                : base(plan, matches) { }
            public int Limit => Plan.Limit;
            public string UsageKey => Plan.UsageKey;
            public bool CountNegatedActivation => !Plan.Refund;
        }

        sealed class InstanceHandler : LimitedHandler, IActivationInstanceUsageLimit
        {
            public InstanceHandler(ActivationPlan plan) : base(plan) { }
        }

        class InstanceTriggerHandler : LimitedTriggerHandler, IActivationInstanceUsageLimit
        {
            public InstanceTriggerHandler(ActivationPlan plan, Func<EffectContext, DuelEvent, bool> matches)
                : base(plan, matches) { }
        }
    }
}
