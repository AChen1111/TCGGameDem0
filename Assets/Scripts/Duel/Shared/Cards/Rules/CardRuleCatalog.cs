using System;
using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    public sealed class CardRuleCatalog
    {
        readonly DuelCardCatalog m_printed;
        readonly Dictionary<string, CardRules> m_rules;
        public IReadOnlyList<CardRules> Cards { get; }
        public CardRuleCatalog(DuelCardCatalog printed, IEnumerable<CardRules> rules)
        {
            m_printed = printed;
            Cards = Array.AsReadOnly(rules.ToArray());
            m_rules = Cards.ToDictionary(card => card.CardId, StringComparer.Ordinal);
            foreach (var card in Cards)
            {
                if (!printed.Get(card.CardId).IsNormal && card.Support.Requirements.Count == 0)
                    throw new InvalidOperationException("Effect card has no support requirements: " + card.CardId);
                if (card.Support.Requirements.Select(rule => rule.Id).Distinct(StringComparer.Ordinal).Count()
                    != card.Support.Requirements.Count)
                    throw new InvalidOperationException("Duplicate rule requirement: " + card.CardId);
                var abilities = card.CreateAbilities().ToArray();
                var continuous = card.CreateContinuousRules().ToArray();
                if (abilities.Select(a => a.AbilityId).Distinct(StringComparer.Ordinal).Count() != abilities.Length
                    || continuous.Select(r => r.RuleId).Distinct(StringComparer.Ordinal).Count() != continuous.Length)
                    throw new InvalidOperationException("Duplicate compiled handler: " + card.CardId);
                foreach (var ability in abilities)
                    if (ability.CardId != card.CardId || !card.Support.Requirements.Any(rule => rule.Id == ability.AbilityId
                        && rule.Kind == CardRuleKind.ActivatedAbility && rule.IsImplemented))
                        throw new InvalidOperationException("Ability not declared as implemented: " + ability.AbilityId);
                foreach (var rule in continuous)
                    if (!card.Support.Requirements.Any(requirement => requirement.Id == rule.RuleId
                        && requirement.Kind == CardRuleKind.ContinuousRule && requirement.IsImplemented))
                        throw new InvalidOperationException("Continuous rule not declared as implemented: " + rule.RuleId);
                foreach (var rule in card.Support.Requirements.Where(requirement => requirement.IsImplemented))
                    if (rule.Kind == CardRuleKind.ActivatedAbility && !abilities.Any(ability => ability.AbilityId == rule.Id)
                        || rule.Kind == CardRuleKind.ContinuousRule && !continuous.Any(continuousRule => continuousRule.RuleId == rule.Id))
                        throw new InvalidOperationException("Implemented rule has no handler: " + rule.Id);
            }
        }
        public CardRules Get(string cardId) => m_rules[m_printed.ResolveCardId(cardId)];
        public IReadOnlyList<MissingCardRule> CheckDeckSupport(IEnumerable<string> cardIds) =>
            Array.AsReadOnly(cardIds.Select(m_printed.ResolveCardId).Distinct(StringComparer.Ordinal)
                .OrderBy(id => id, StringComparer.Ordinal)
                .SelectMany(id => Get(id).Support.Requirements.Where(rule => !rule.IsImplemented)
                    .Select(rule => new MissingCardRule(id, rule))).ToArray());
        public static CardRuleCatalog CreateDefault(DuelCardCatalog printed) => printed.Rules;

        internal static CardRuleCatalog Compile(DuelCardCatalog printed, IReadOnlyDictionary<string, string> source,
            out string fingerprint)
        {
            if (source.Count != printed.Cards.Count)
                throw new FormatException("Each card must have exactly one GameConfig/Effects definition");
            var rules = new List<CardRules>(source.Count);
            var identity = new System.Text.StringBuilder();
            identity.Append(printed.Recipes.Fingerprint).Append('\n');
            var compiled = new HashSet<string>(StringComparer.Ordinal);
            var references = new List<(string Owner, string Program)>();
            foreach (var card in printed.Cards.OrderBy(c => c.CardId, StringComparer.Ordinal))
            {
                if (!source.TryGetValue(card.CardId, out string json))
                    throw new FormatException("Missing rules for " + card.CardId);
                try
                {
                    var definition = ConfiguredCardRules.Parse(json);
                    if (card.IsNormal && definition.programs.Length != 0 || card.Kind != RuleCardKind.Monster && definition.procedures.Length != 0)
                        throw new FormatException("Ability or summon procedure is incompatible with this card type");
                    rules.Add(new ConfiguredCardRules(card.CardId, definition, printed.Recipes));
                    foreach (var program in definition.programs)
                    {
                        compiled.Add(program.Id);
                        if (program.Kind == "Triggered" && !card.Abilities.Any(a => a.Id == program.Id))
                            throw new FormatException("Missing trigger prompt for " + program.Id);
                        foreach (var action in program.Actions)
                            if (action.Op == "GrantEffect" || action.Op == "CopyEffect" || action.Op == "RemoveEffect")
                                references.Add((program.Id, action.Program));
                    }
                    // Canonicalize field defaults and whitespace before calculating the package identity.
                    identity.Append(card.CardId).Append('\n')
                        .Append(Newtonsoft.Json.JsonConvert.SerializeObject(definition)).Append('\n');
                }
                catch (Exception error) when (error is ArgumentException || error is FormatException
                    || error is InvalidOperationException || error is Newtonsoft.Json.JsonException)
                {
                    throw new FormatException("GameConfig/Effects/" + card.CardId + ".json: " + error.Message, error);
                }
            }
            foreach (var reference in references)
                if (!compiled.Contains(reference.Program))
                    throw new FormatException(reference.Owner + ": unknown atom program " + reference.Program);
            using var hash = System.Security.Cryptography.SHA256.Create();
            fingerprint = BitConverter.ToString(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(identity.ToString())))
                .Replace("-", "").ToLowerInvariant();
            return new CardRuleCatalog(printed, rules);
        }
    }
}
