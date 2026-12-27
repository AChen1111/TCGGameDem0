using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AChen.Duel.Core
{
    public sealed partial class DuelEngine
    {
        // 状态和回放只持有规则编号、赋予序号和来源/目标引用。编译结果仅在本对局内复用。
        sealed class BoundGrant
        {
            public readonly IAbilityHandler Ability;
            public readonly ICardContinuousRule Continuous;
            public BoundGrant(string hostId, string runtimeId, AtomProgram program)
            {
                if (program.Kind == "Continuous")
                    Continuous = AtomCompiler.CompileContinuous(ProgramOwner(program.Id), program);
                else Ability = AtomCompiler.BindGrant(hostId, runtimeId, program);
            }
        }

        readonly Dictionary<string, BoundGrant> m_grantBindings = new Dictionary<string, BoundGrant>(StringComparer.Ordinal);
        static string ProgramOwner(string id) => id.Substring(0, id.IndexOf('.'));
        static string GrantKey(string programId, long id) => programId + "@" + id.ToString(CultureInfo.InvariantCulture);
        static string GrantKey(DuelEffectRecord record) => GrantKey(record.ProgramId, record.Id);
        static string OriginalProgram(string id)
        {
            int pos = id.IndexOf('@');
            return pos < 0 ? id : id.Substring(0, pos);
        }

        internal long GrantProgram(EffectContext context, DuelCardState target, string programId, int expiresTurn, bool requiresSource)
        {
            // 先绑定已验证的原子程序，再分配效果序号，禁止把原生卡类注册到整套卡库。
            string key = GrantKey(programId, State.NextEffectId);
            var binding = new BoundGrant(target.DefinitionId, key, m_catalog.CopyProgram(programId));
            var record = new DuelEffectRecord { Kind = EffectRecordKind.GrantedAbility, Target = target.Ref,
                ProgramId = programId, ExpiresTurn = expiresTurn, RequiresSource = requiresSource };
            m_grantBindings.Add(key, binding);
            context.AddEffect(record);
            return record.Id;
        }

        internal bool OwnsProgram(DuelCardState donor, string programId) =>
            donor.DefinitionId == ProgramOwner(programId) || State.Effects.Any(e => e.ProgramId == programId && ActiveGrant(e, donor));

        internal bool RevokeProgram(CardRef source, long id) =>
            RevokeGrants(e => e.Source.Equals(source) && e.Id == id);
        internal bool RevokePrograms(CardRef source, CardRef target, string programId) =>
            RevokeGrants(e => e.Source.Equals(source) && e.Target.Equals(target) && e.ProgramId == programId);

        bool RevokeGrants(Predicate<DuelEffectRecord> match)
        {
            if (State.Effects.RemoveAll(e => e.Kind == EffectRecordKind.GrantedAbility && match(e)) == 0) return false;
            PruneGrants();
            RefreshCharacteristics();
            return true;
        }

        void PruneGrants()
        {
            if (m_grantBindings.Count == 0) return;
            var live = State.Effects.Where(e => e.Kind == EffectRecordKind.GrantedAbility).Select(GrantKey);
            foreach (string key in m_grantBindings.Keys.Except(live, StringComparer.Ordinal).ToArray())
                m_grantBindings.Remove(key);
        }

        bool ActiveGrant(DuelEffectRecord record, DuelCardState target) =>
            record.Kind == EffectRecordKind.GrantedAbility && record.Target.Equals(target.Ref)
            && (record.ExpiresTurn == 0 || record.ExpiresTurn >= State.Turn)
            && (!record.RequiresSource || State.Cards.Any(c => c.Ref.Equals(record.Source)
                && OnField(c) && IsPublic(c) && !c.Negated));

        BoundGrant Binding(DuelEffectRecord record, DuelCardState card)
        {
            string key = GrantKey(record);
            if (!m_grantBindings.TryGetValue(key, out var bound))
            {
                bound = new BoundGrant(card.DefinitionId, key, m_catalog.CopyProgram(record.ProgramId));
                m_grantBindings.Add(key, bound);
            }
            return bound;
        }

        // 已入链后，支付代价或更高链节可能使目标移区、撤销能力。链节持有的编号足以恢复执行。
        IAbilityHandler LinkAbility(DuelChainLink link)
        {
            if (m_abilities.TryGet(link.AbilityId, out var printed)) return printed;
            if (m_grantBindings.TryGetValue(link.AbilityId, out var bound)) return bound.Ability;
            return AtomCompiler.BindGrant(link.DefinitionId, link.AbilityId,
                m_catalog.CopyProgram(OriginalProgram(link.AbilityId)));
        }

        IAbilityHandler ActiveAbility(DuelCardState card, string id)
        {
            if (m_abilities.TryGet(id, out var printed)) return printed;
            foreach (var record in State.Effects)
                if (ActiveGrant(record, card) && GrantKey(record) == id) return Binding(record, card).Ability;
            return null;
        }

        IAbilityHandler TriggerAbility(PendingTrigger trigger) =>
            ActiveAbility(Card(trigger.Source.InstanceId), trigger.AbilityId);

        IEnumerable<(IAbilityHandler Ability, long Since)> AbilitiesFor(DuelCardState card)
        {
            foreach (var ability in m_abilities.Handlers)
                if (ability.CardId == card.DefinitionId) yield return (ability, 0);
            foreach (var record in State.Effects)
                if (ActiveGrant(record, card) && Binding(record, card).Ability is IAbilityHandler granted)
                    yield return (granted, record.CreatedEventId);
        }
    }
}
