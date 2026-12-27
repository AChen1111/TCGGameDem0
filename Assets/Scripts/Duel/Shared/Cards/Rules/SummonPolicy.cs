using System;
using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    /// <summary>可选的逐卡召唤限制。配置使用枚举名称；编译后不再解析文本，也不保留可写的配置引用。</summary>
    [Serializable]
    public sealed class SummonPolicy
    {
        public string[] AllowedMethods = Array.Empty<string>();
        public bool MethodsOnlyFromExtra;
        public bool AllowProperRevival;
        public bool OncePerTurn;
        public string[] ForbiddenMaterialFor = Array.Empty<string>();
        public bool BlockEffectSpecialSummon;
        public bool SuppressModifiersWhenNegated;
        public string ContactDestination = "Graveyard";
        public int UniqueMonsterSet;
        public string UniqueMonsterSetId = "";

        public void Validate() => Compile();

        internal CompiledSummonPolicy Compile() => new CompiledSummonPolicy(this);
    }

    internal sealed class CompiledSummonPolicy
    {
        readonly SummonMethod[] m_methods;
        readonly RuleMonsterType[] m_forbidden;
        readonly bool m_fromExtraOnly;
        readonly bool m_revival;
        readonly bool m_once;
        readonly int m_uniqueMonsterSet;
        internal bool BlockEffectSpecialSummon { get; }
        internal bool SuppressModifiersWhenNegated { get; }
        internal DuelZone ContactDestination { get; }
        internal bool IsConfigured => m_methods.Length > 0 || m_forbidden.Length > 0 || m_once
            || BlockEffectSpecialSummon || SuppressModifiersWhenNegated || ContactDestination != DuelZone.Graveyard;

        internal CompiledSummonPolicy(SummonPolicy data)
        {
            m_methods = ParseNames<SummonMethod>(data.AllowedMethods);
            m_forbidden = ParseNames<RuleMonsterType>(data.ForbiddenMaterialFor);
            m_fromExtraOnly = data.MethodsOnlyFromExtra;
            m_revival = data.AllowProperRevival;
            m_once = data.OncePerTurn;
            m_uniqueMonsterSet = data.UniqueMonsterSet;
            if (m_uniqueMonsterSet < 0 || m_uniqueMonsterSet > 65535
                || (m_uniqueMonsterSet == 0) != (data.UniqueMonsterSetId.Length == 0))
                throw new FormatException("场上唯一限制需要同时指定系列编号和规则编号");
            BlockEffectSpecialSummon = data.BlockEffectSpecialSummon;
            SuppressModifiersWhenNegated = data.SuppressModifiersWhenNegated;
            ContactDestination = data.ContactDestination switch
            {
                "Graveyard" => DuelZone.Graveyard,
                "Deck" => DuelZone.Deck,
                "Banished" => DuelZone.Banished,
                _ => throw new FormatException("无效的接触融合素材去向：" + data.ContactDestination)
            };
            if (m_forbidden.Contains(RuleMonsterType.None))
                throw new FormatException("不能将 None 作为召唤素材限制类型");
            if ((m_fromExtraOnly || m_revival) && m_methods.Length == 0)
                throw new FormatException("限定额外卡组出场或正规召唤后复活时需声明允许的召唤方式");
            if (m_revival && (m_fromExtraOnly || BlockEffectSpecialSummon || m_methods.Contains(SummonMethod.Effect))
                || BlockEffectSpecialSummon && m_methods.Contains(SummonMethod.Effect))
                throw new FormatException("效果特殊召唤与正规召唤后的复活限制互相冲突");
        }

        static T[] ParseNames<T>(string[] names) where T : struct, Enum
        {
            if (names.Distinct(StringComparer.Ordinal).Count() != names.Length)
                throw new FormatException("重复的召唤策略参数：" + typeof(T).Name);
            return names.Select(name => Enum.TryParse<T>(name, false, out var value)
                && Enum.IsDefined(typeof(T), value) && value.ToString() == name ? value
                : throw new FormatException("无效的 " + typeof(T).Name + "：" + name)).ToArray();
        }

        internal bool AllowsMaterialFor(RuleMonsterType type) => !m_forbidden.Contains(type);

        internal bool AllowsEntry(DuelCardState card, int controller, DuelState state, DuelCardCatalog catalog,
            IReadOnlyList<DuelCardState> leaving) => m_uniqueMonsterSet == 0 || !state.Cards.Any(other =>
                other.InstanceId != card.InstanceId && other.Controller == controller
                && (other.Zone == DuelZone.Monster || other.Zone == DuelZone.ExtraMonster) && DuelEngine.IsPublic(other)
                && (leaving == null || !leaving.Contains(other)) && catalog.Get(other.DefinitionId).BelongsTo(m_uniqueMonsterSet));

        internal bool Allows(string cardId, DuelCardState card, int player, DuelState state, SummonMethod method)
        {
            if (method == SummonMethod.Effect && BlockEffectSpecialSummon) return false;
            if (m_once && state.TurnFacts.Any(f => f.Kind == DuelEventKind.Summoned && f.Player == player
                && f.DefinitionId == cardId && f.SummonMethod != SummonMethod.Normal && f.SummonMethod != SummonMethod.Flip))
                return false;
            if (m_methods.Length == 0 || m_methods.Contains(method)) return true;
            if (card.Zone == DuelZone.ExtraDeck) return false;
            return m_fromExtraOnly || m_revival && method == SummonMethod.Effect && card.ProperlySummoned;
        }
    }
}
