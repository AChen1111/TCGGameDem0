using System;
using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        // 只有声明对应能力时才暴露该接口，调度器据此开放召唤无效窗口或双对象选择。
        static bool IsSpecial(AtomProgram program) => program.Costs.Any(x =>
            x.Op == "SelectSecondTarget" || x.Op == "DeclareName" || x.Op == "SelectTargetPairs")
            || program.Actions.Any(x => x.Op == "NegateSummonOrCard" || x.Op == "Mode");

        static IAbilityHandler SpecialHandler(ActivationPlan plan, AtomProgram program)
        {
            if (program.Costs.Any(n => n.Op == "SelectTargetPairs"))
            {
                if (plan.RequiresTarget || plan.Limit < 1 || plan.Costs.Length != 1 || program.UsageKey == "$instance"
                    || program.Actions.Any(x => x.Op == "Mode" || x.Op == "NegateSummonOrCard"))
                    throw new FormatException(program.Id + " 配对取对象需要按卡名限次、独立的选卡入口");
                return program.Kind == "Triggered"
                    ? new PairedTriggerHandler(plan, CompileEvent(program))
                    : new TwoTargetHandler(plan);
            }
            if (program.Kind == "Triggered" && program.Limit == 0 && !plan.RequiresTarget
                && plan.MaxCosts == 0 && program.Actions[0].Op == "Mode")
                return new TriggerModeHandler(plan, program);
            if (program.Kind != "Activated" || program.UsageKey == "$instance")
                throw new FormatException(program.Id + " 特殊发动方式要求主动效果和非实例限次");
            bool pair = program.Costs.Any(x => x.Op == "SelectSecondTarget");
            bool response = program.Actions.Any(x => x.Op == "NegateSummonOrCard");
            bool modes = program.Actions.Any(x => x.Op == "Mode");
            bool declared = plan.Costs.Any(cost => cost is DeclareNameCost);
            if ((pair ? 1 : 0) + (response ? 1 : 0) + (modes ? 1 : 0) + (declared ? 1 : 0) != 1)
                throw new FormatException(program.Id + " 发动策略不能重叠");
            if (declared && plan.Limit > 0) return new NameDeclarationHandler(plan);
            if (pair)
            {
                if (!plan.RequiresTarget || plan.Limit == 0)
                    throw new FormatException(program.Id + " 双对象效果需指定主对象和限次");
                return new TwoTargetHandler(plan);
            }
            if (response && plan.Limit == 0) return new SummonResponseHandler(plan);
            if (modes && plan.Limit > 0 && !plan.RequiresTarget)
                return new LimitedModeHandler(plan, program);
            throw new FormatException("不支持的发动策略 " + plan.Id);
        }

        sealed class TwoTargetHandler : LimitedHandler, IActivationSelectedTargets
        {
            public TwoTargetHandler(ActivationPlan plan) : base(plan) { }
        }

        sealed class PairedTriggerHandler : LimitedTriggerHandler, IActivationSelectedTargets
        {
            public PairedTriggerHandler(ActivationPlan plan, Func<EffectContext, DuelEvent, bool> trigger)
                : base(plan, trigger) { }
        }

        sealed class SummonResponseHandler : Handler, ISummonNegation
        {
            public SummonResponseHandler(ActivationPlan plan) : base(plan) { }
        }

        sealed class NameDeclarationHandler : LimitedHandler, IActivationNameDeclaration, IAbilityHandler
        {
            readonly DeclareNameCost m_declaration;
            public NameDeclarationHandler(ActivationPlan plan) : base(plan) =>
                m_declaration = plan.Costs.OfType<DeclareNameCost>().Single();
            public RuleCardKind DeclaredKind => m_declaration.Kind;
            public IEnumerable<string> NameCandidates(EffectContext context) => m_declaration.Names(context);
            string IAbilityHandler.ValidateActivation(EffectContext context, DuelCommand command)
            {
                string error = base.ValidateActivation(context, command);
                return error.Length == 0 ? m_declaration.Validate(context, command) : error;
            }
        }

        static AtomStep CompileSummonResponse() => new AtomStep
        {
            CanActivate = c => c.Source.SetTurn < c.State.Turn && (c.State.Chain.Count > 0
                ? c.State.Chain.Last().IsCardActivation && c.State.Chain.Last().ActivationKind != RuleCardKind.Monster
                : c.State.PendingSummonId != 0 && DuelEngine.OnField(c.Card(c.State.PendingSummonId))),
            Execute = (c, link) =>
            {
                if (link.Number > 1)
                {
                    c.State.Chain.Single(previous => previous.Number == link.Number - 1).ActivationNegated = true;
                    return true;
                }
                // 召唤无效时从召唤前的快照恢复正规出场资格，同时保留移区流程的叠放素材处理。
                var monster = c.State.Cards.FirstOrDefault(card => card.InstanceId == c.State.PendingSummonId && DuelEngine.OnField(card));
                if (monster == null || !c.IsAffected(monster)) return true;
                var before = c.State.PendingSummonBefore;
                c.State.PendingSummonId = 0;
                c.State.PendingSummonBefore = null;
                monster.ProperlySummoned = before.ProperlySummoned;
                monster.SummonMethod = before.SummonMethod;
                c.Move(monster, DuelZone.Graveyard, cause: MoveCause.ActivationNegated);
                c.Engine.Emit(DuelEventKind.Destroyed, before.Controller, monster, from: before.Zone,
                    cause: MoveCause.Effect, effectSource: link.Source, effectPlayer: c.Player,
                    before: before, after: c.Engine.Snapshot(monster));
                return true;
            }
        };

        // 每个 Mode 节点后直到下一个 Mode 为一条备选序列。发动前选择一次，结算只沿选中的序列前进。
        sealed class TriggerModeHandler : ModeHandler, ITriggeredAbility
        {
            readonly Func<EffectContext,DuelEvent,bool> m_event;
            public TriggerModeHandler(ActivationPlan plan, AtomProgram program) : base(plan, program) =>
                m_event = CompileEvent(program);
            public bool Mandatory => m_plan.Mandatory;
            public bool OptionalWhen => m_plan.OptionalWhen;
            public bool IsTriggered(EffectContext c, DuelEvent fact) => m_event(c, fact);
        }

        sealed class LimitedModeHandler : ModeHandler, IActivationUsageLimit
        {
            public LimitedModeHandler(ActivationPlan plan, AtomProgram program) : base(plan, program) { }
            public string UsageKey => m_plan.UsageKey;
            public int Limit => m_plan.Limit;
            public bool CountNegatedActivation => !m_plan.Refund;
        }

        class ModeHandler : IAbilityHandler, IActivationModeSelection, IActivationSourcePolicy, IActivationCostSelection
        {
            readonly List<(string Id, string Label, Handler Branch)> m_modes = new List<(string, string, Handler)>();
            protected readonly ActivationPlan m_plan;
            public ModeHandler(ActivationPlan plan, AtomProgram program)
            {
                m_plan = plan;
                var actions = program.Actions;
                if (actions[0].Op != "Mode") throw new FormatException(program.Id + " 必须以模式节点开始");
                int index = 0;
                while (index < actions.Length)
                {
                    var marker = actions[index++];
                    int first = index;
                    while (index < actions.Length && actions[index].Op != "Mode") index++;
                    if (marker.Program.Length == 0 || marker.Prompt.Length == 0 || index == first || m_modes.Any(x => x.Id == marker.Program))
                        throw new FormatException(program.Id + " 需要唯一模式编号、提示文本和非空动作");
                    var conditions = new List<AtomNode>(program.Conditions);
                    if (marker.Value > 0) conditions.Add(new AtomNode { Op = "StatsAtLeast", Value = marker.Value });
                    if (marker.ValueFrom == "HasOpenMonsterSlot") conditions.Add(new AtomNode { Op = "HasOpenMonsterSlot" });
                    if (marker.Subject.Length > 0)
                        conditions.Add(new AtomNode { Op = "Exists", Subject = marker.Subject, Filter = marker.Filter });
                    var branch = new AtomProgram
                    {
                        Id = program.Id, Speed = program.Speed, Conditions = conditions.ToArray(), Costs = program.Costs,
                        Actions = actions.Skip(first).Take(index - first).ToArray()
                    };
                    m_modes.Add((marker.Program, marker.Prompt, new Handler(new ActivationPlan(plan.CardId, branch, plan.Zones))));
                }
            }
            public string CardId => m_plan.CardId;
            public string AbilityId => m_plan.Id;
            public int MinCosts => m_plan.MinCosts;
            public int MaxCosts => m_plan.MaxCosts;
            public IEnumerable<DuelCardState> CostCandidates(EffectContext c) => m_modes[0].Branch.CostCandidates(c);
            public int Speed => m_plan.Speed;
            public bool AllowsSource(EffectContext c) => m_modes[0].Branch.AllowsSource(c);
            public IEnumerable<AbilityMode> Modes(EffectContext c) => m_modes.Where(x => x.Branch.CanActivate(c))
                .Select(x => new AbilityMode { Id = x.Id, Label = x.Label, Categories = x.Branch.Categories });
            public bool CanActivate(EffectContext c) => Modes(c).Any();
            public string ValidateActivation(EffectContext c, DuelCommand command) => command.Options.Length == 1
                && Modes(c).Any(mode => mode.Id == command.Options[0])
                    ? m_modes.Single(x => x.Id == command.Options[0]).Branch.ValidateActivation(c, command)
                    : "INVALID_ACTIVATION_MODE";
            public void PayCost(EffectContext c, DuelCommand command, DuelChainLink link) =>
                m_modes.Single(x => x.Id == link.ModeId).Branch.PayCost(c, command, link);
            public void Resolve(EffectContext c, DuelChainLink link) =>
                m_modes.Single(x => x.Id == link.ModeId).Branch.Resolve(c, link);
        }
    }
}
