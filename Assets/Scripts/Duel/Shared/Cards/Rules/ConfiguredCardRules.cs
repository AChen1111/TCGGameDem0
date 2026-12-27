using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AChen.Duel.Core
{
    /// <summary>由同一份卡库快照编译的召唤手续、限制与效果，共享稳定的规则编号。</summary>
    internal sealed class ConfiguredCardRules : CardRules
    {
        readonly ConfiguredSummonProcedure[] m_procedures;
        readonly CompiledSummonPolicy m_policy;
        readonly SummonRecipe m_recipe;
        readonly bool m_hasRecipe;
        readonly IReadOnlyDictionary<string, AtomProgram> m_programs;
        readonly IAbilityHandler[] m_abilities;
        readonly ICardContinuousRule[] m_continuous;
        public override string CardId { get; }
        public override CardRuleSupport Support { get; }

        internal AtomProgram CopyProgram(string abilityId) =>
            JsonConvert.DeserializeObject<AtomProgram>(JsonConvert.SerializeObject(m_programs[abilityId]));

        internal static AtomFile Parse(string json)
        {
            var root = JObject.Parse(json, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (root["programs"]?.Type != JTokenType.Array
                || root.Property("procedures") is JProperty array && array.Value.Type != JTokenType.Array)
                throw new FormatException("Expected programs and optional procedures arrays");
            if (root.Descendants().Any(t => t.Type == JTokenType.Null))
                throw new FormatException("Rule values cannot be null");
            if (root.Property("policy") is JProperty p &&
                p.Value.Type != JTokenType.Object)
                throw new FormatException("Invalid summon policy");
            return root.ToObject<AtomFile>(JsonSerializer.Create(new JsonSerializerSettings
            {
                MissingMemberHandling = MissingMemberHandling.Error, TypeNameHandling = TypeNameHandling.None
            }));
        }

        internal ConfiguredCardRules(string id, AtomFile file, SummonRecipeCatalog recipes)
        {
            CardId = id;
            m_policy = file.policy.Compile();
            m_hasRecipe = recipes.TryGet(id, out m_recipe);
            var requirements = new List<CardRuleRequirement>();
            var abilities = new List<IAbilityHandler>();
            var continuous = new List<ICardContinuousRule>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            m_procedures = file.procedures.Select(config => config.Compile(id)).ToArray();
            foreach (var procedure in m_procedures)
            {
                if (!ids.Add(procedure.Id)) throw new FormatException("Duplicate rule: " + procedure.Id);
                requirements.Add(CardRuleRequirement.Done(procedure.Id, CardRuleKind.SummonProcedure));
            }
            if (file.policy.UniqueMonsterSet != 0)
            {
                string ruleId = file.policy.UniqueMonsterSetId;
                SummonProcedure.ValidateId(id, ruleId);
                if (!ids.Add(ruleId)) throw new FormatException("Duplicate rule: " + ruleId);
                requirements.Add(CardRuleRequirement.Done(ruleId, CardRuleKind.Restriction, "unique-monster-set"));
            }
            if (m_policy.IsConfigured)
            {
                if (!ids.Add(id + ".restrictions")) throw new FormatException("Duplicate rule: " + id + ".restrictions");
                requirements.Add(CardRuleRequirement.Done(id + ".restrictions", CardRuleKind.Restriction, "summon-policy"));
            }
            if (m_hasRecipe && ids.Add(id + ".summon"))
                requirements.Add(CardRuleRequirement.Done(id + ".summon", CardRuleKind.SummonProcedure, "summon-materials"));
            foreach (var program in file.programs)
            {
                if (!ids.Add(program.Id)) throw new FormatException("Duplicate rule: " + program.Id);
                bool passive = program.Kind == "Continuous";
                requirements.Add(CardRuleRequirement.Done(program.Id,
                    passive ? CardRuleKind.ContinuousRule : CardRuleKind.ActivatedAbility));
                if (passive) continuous.Add(AtomCompiler.CompileContinuous(id, program));
                else abilities.Add(AtomCompiler.CompileAbility(id, program));
            }
            Support = new CardRuleSupport(requirements.ToArray());
            m_programs = file.programs.ToDictionary(p => p.Id, StringComparer.Ordinal);
            m_abilities = abilities.OrderBy(a => a.AbilityId, StringComparer.Ordinal).ToArray();
            m_continuous = continuous.OrderBy(r => r.RuleId, StringComparer.Ordinal).ToArray();
        }

        public override IEnumerable<IAbilityHandler> CreateAbilities() => m_abilities;
        public override IEnumerable<ICardContinuousRule> CreateContinuousRules() => m_continuous;
        public override IEnumerable<ICardSummonProcedure> CreateSummonProcedures() => m_procedures;
        public override bool SuppressSummonModifiersWhenNegated => m_policy.SuppressModifiersWhenNegated;
        public override void ResolveReplacement(EffectContext context, DuelChainLink link, string program)
        {
            if (program == "atom.destroy") AtomCompiler.ResolveDestroyReplacement(context, link);
            else base.ResolveReplacement(context, link, program);
        }
        public override void AfterSummonConfirmed(EffectContext context)
        {
            foreach (var procedure in m_procedures) procedure.AfterSummonConfirmed(context);
        }
        public override bool HasSummonRecipe => m_hasRecipe;
        public override int MinSummonMaterials => m_hasRecipe ? m_recipe.MinSummonMaterials : base.MinSummonMaterials;
        public override int MaxSummonMaterials => m_hasRecipe ? m_recipe.MaxSummonMaterials : base.MaxSummonMaterials;
        public override DuelZone ContactMaterialDestination => m_policy.ContactDestination;
        public override IReadOnlyList<string> NamedFusionMaterials => m_hasRecipe ? m_recipe.NamedFusionMaterials : base.NamedFusionMaterials;
        public override bool MatchesSummonMaterials(CardDefinition target, IReadOnlyList<DuelCardState> materials, DuelCardCatalog catalog) =>
            m_hasRecipe && m_recipe.MatchesSummonMaterials(target, materials, catalog);
        public override bool CanUseAsMaterial(CardDefinition target, DuelCardState material, DuelState state) =>
            m_policy.AllowsMaterialFor(target.MonsterType);
        public override bool AllowsEffectSpecialSummon(DuelCardState card, int player, DuelState state) =>
            !m_policy.BlockEffectSpecialSummon;
        public override bool AllowsSummonMethod(DuelCardState card, int player, DuelState state, SummonMethod method) =>
            m_policy.Allows(CardId, card, player, state, method);
        public override bool AllowsMonsterZoneEntry(DuelCardState card, int controller, DuelState state, DuelCardCatalog catalog,
            IReadOnlyList<DuelCardState> leaving = null) =>
            m_policy.AllowsEntry(card, controller, state, catalog, leaving);
    }
}
