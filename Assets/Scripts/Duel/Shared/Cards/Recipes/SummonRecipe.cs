using System;
using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    /// <summary>由 GameConfig/Summon 导出的素材配方。区域、召唤时点、连接值及替代手续仍由引擎判定。</summary>
    public sealed class SummonRecipe
    {
        readonly MaterialPattern[] m_alternatives;
        public int MinSummonMaterials { get; }
        public int MaxSummonMaterials { get; }
        public IReadOnlyList<string> NamedFusionMaterials { get; }

        internal SummonRecipe(string[] namedMaterials, params MaterialPattern[] alternatives)
        {
            NamedFusionMaterials = Array.AsReadOnly(namedMaterials);
            m_alternatives = alternatives;
            MinSummonMaterials = alternatives.Min(option => option.Minimum);
            MaxSummonMaterials = alternatives.Max(option => option.Maximum);
        }

        public bool MatchesSummonMaterials(CardDefinition target, IReadOnlyList<DuelCardState> materials, DuelCardCatalog catalog)
        {
            foreach (var pattern in m_alternatives)
                if (pattern.Matches(target, materials, catalog)) return true;
            return false;
        }
    }

    /// <summary>每个分支独立匹配。所有素材先验证共同条件，再验证数量、整体关系和不同素材的分工。</summary>
    internal sealed class MaterialPattern
    {
        internal int Minimum { get; }
        internal int Maximum { get; }
        internal MaterialFilter All { get; set; } = MaterialFilter.Unrestricted;
        internal MaterialFilter[] AnyOfEach { get; set; } = Array.Empty<MaterialFilter>();
        internal MaterialFilter Anchor { get; set; } = MaterialFilter.Unrestricted;
        internal MaterialFilter Others { get; set; } = MaterialFilter.Unrestricted;
        internal bool DistinctAttributes { get; set; }
        internal bool DistinctInstances { get; set; }
        internal bool MatchTotalLevel { get; set; }

        internal MaterialPattern(int min, int max)
        {
            Minimum = min;
            Maximum = max;
        }

        internal bool Matches(CardDefinition target, IReadOnlyList<DuelCardState> materials, DuelCardCatalog catalog)
        {
            if (materials.Count < Minimum || materials.Count > Maximum) return false;
            int total = 0;
            for (int i = 0; i < materials.Count; i++)
            {
                var card = materials[i];
                if (!All.Matches(target, card, catalog)) return false;
                if (MatchTotalLevel) total += card.CurrentLevel;
                if (DistinctAttributes || DistinctInstances)
                    for (int j = 0; j < i; j++)
                        if (DistinctAttributes && card.CurrentAttribute == materials[j].CurrentAttribute
                            || DistinctInstances && card.InstanceId == materials[j].InstanceId) return false;
            }
            if (MatchTotalLevel && total != target.Level) return false;

            // 每组存在性条件独立满足，允许同一张素材同时符合多个条件。
            foreach (var filter in AnyOfEach)
            {
                bool found = false;
                for (int i = 0; i < materials.Count; i++)
                    if (filter.Matches(target, materials[i], catalog)) { found = true; break; }
                if (!found) return false;
            }

            // 指定素材与其他素材必须占据不同位置；逐个尝试，选择顺序不影响结果。
            if (Anchor == MaterialFilter.Unrestricted) return true;
            for (int i = 0; i < materials.Count; i++)
            {
                if (!Anchor.Matches(target, materials[i], catalog)) continue;
                bool accepted = true;
                for (int j = 0; j < materials.Count; j++)
                    if (i != j && (materials[i] == materials[j] || !Others.Matches(target, materials[j], catalog)))
                    { accepted = false; break; }
                if (accepted) return true;
            }
            return false;
        }
    }

    /// <summary>区分印刷资料和效果修改后的当前值。字段在导出时校验并转换为决斗内核编码。</summary>
    internal sealed class MaterialFilter
    {
        internal static readonly MaterialFilter Unrestricted = new MaterialFilter();
        internal int Level { get; set; }
        internal int MinLevel { get; set; }
        internal int MaxLevel { get; set; }
        internal int Rank { get; set; }
        internal int SetCode { get; set; }
        internal int PrintedRace { get; set; }
        internal int CurrentRace { get; set; }
        internal int[] Attribute { get; set; } = Array.Empty<int>();
        internal int HasAttribute { get; set; }
        internal int ExceptAttribute { get; set; }
        internal RuleMonsterType MonsterType { get; set; }
        internal string CurrentNameId { get; set; } = "";
        internal bool? PrintedNormal { get; set; }
        internal bool? CurrentNormal { get; set; }
        internal bool? Tuner { get; set; }
        internal bool ExcludeSelf { get; set; }
        internal bool MonsterOnly { get; set; }

        internal bool Matches(CardDefinition target, DuelCardState material, DuelCardCatalog catalog)
        {
            if (this == Unrestricted) return true;
            if (Level > 0 && material.CurrentLevel != Level
                || MinLevel > 0 && material.CurrentLevel < MinLevel
                || MaxLevel > 0 && material.CurrentLevel > MaxLevel
                || CurrentRace > 0 && material.CurrentRace != CurrentRace
                || Attribute.Length > 0 && Array.IndexOf(Attribute, material.CurrentAttribute) < 0
                || HasAttribute != 0 && (material.CurrentAttribute & HasAttribute) == 0
                || ExceptAttribute != 0 && material.CurrentAttribute == ExceptAttribute
                || CurrentNameId.Length > 0 && material.CurrentNameId != CurrentNameId
                || CurrentNormal.HasValue && CurrentNormal.Value != material.CurrentNormal
                || ExcludeSelf && material.DefinitionId == target.CardId) return false;
            var printed = catalog.Get(material.DefinitionId);
            return (!MonsterOnly || printed.Kind == RuleCardKind.Monster)
                && (PrintedRace == 0 || printed.Kind == RuleCardKind.Monster && printed.Race == PrintedRace)
                && (SetCode == 0 || printed.BelongsTo(SetCode))
                && (MonsterType == RuleMonsterType.None || printed.MonsterType == MonsterType)
                && (Rank == 0 || printed.Rank == Rank)
                && (!PrintedNormal.HasValue || printed.IsNormal == PrintedNormal.Value)
                && (!Tuner.HasValue || printed.IsTuner == Tuner.Value);
        }
    }

}
