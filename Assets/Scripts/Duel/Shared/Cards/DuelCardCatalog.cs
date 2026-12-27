using System;
using System.Collections.Generic;
using System.Linq;
using AChen.Configuration;
using Newtonsoft.Json.Linq;

namespace AChen.Duel.Core
{
    public sealed class DuelCardCatalog
    {
        // A new installation replaces the snapshot for future games only. Live engines retain their own catalog.
        static Lazy<DuelCardCatalog> s_default = new Lazy<DuelCardCatalog>(LoadHostCatalog);
        internal CardRuleCatalog Rules { get; }
        internal DuelAbilityRegistry Abilities { get; }
        public string EffectFingerprint { get; }
        readonly Dictionary<string, CardDefinition> m_names;
        public IReadOnlyList<CardNameDefinition> DeclarationNames { get; }
        public string NameFingerprint { get; }
        readonly Dictionary<string, CardDefinition> m_cards = new Dictionary<string, CardDefinition>(StringComparer.Ordinal);
        readonly Dictionary<string, string> m_artIds;
        public IReadOnlyList<CardDefinition> Cards { get; }
        public string Fingerprint { get; }
        public string BanlistFingerprint { get; }
        internal SummonRecipeCatalog Recipes { get; }
        readonly string m_source;
        DuelCardCatalog(IEnumerable<CardDefinition> cards, Dictionary<string, string> aliases,
            string source, string banlist, SummonRecipeCatalog recipes, IReadOnlyDictionary<string, string> effects)
        {
            Recipes = recipes;
            m_source = source;
            BanlistFingerprint = banlist;
            Cards = Array.AsReadOnly(cards.ToArray());
            foreach (var card in Cards) m_cards.Add(card.CardId, card);
            m_artIds = aliases;
            // 每个原本卡名仅保留一次，异画和同名规则共用宣言标识。
            m_names = Cards.OrderBy(c => c.CardId, StringComparer.Ordinal)
                .GroupBy(c => c.OriginalNameId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            DeclarationNames = Array.AsReadOnly(m_names.Values.Select(c => c.Declaration).OrderBy(n => n.NameId, StringComparer.Ordinal).ToArray());
            NameFingerprint = DuelCardDataDigest.ComputeNames(DeclarationNames);
            Fingerprint = DuelCardDataDigest.Compute(Cards, m_artIds, source);
            Rules = CardRuleCatalog.Compile(this, effects, out string fingerprint);
            EffectFingerprint = fingerprint;
            Abilities = DuelAbilityRegistry.Create(Rules);
        }
        public string ResolveCardId(string cardId) => m_artIds.TryGetValue(cardId, out string ruleId) ? ruleId : cardId;
        public CardDefinition Get(string cardId) => m_cards[ResolveCardId(cardId)];
        public AtomProgram CopyProgram(string abilityId) =>
            ((ConfiguredCardRules)Rules.Get(abilityId.Substring(0, abilityId.IndexOf('.')))).CopyProgram(abilityId);
        public string DeclarationCardId(string nameId) => m_names[nameId].CardId;
        public bool CanDeclare(string nameId, RuleCardKind kind) =>
            m_names.TryGetValue(nameId, out var name) && name.Kind == kind;
        public static DuelCardCatalog CreateDefault() => s_default.Value;

        public static DuelCardCatalog FromEffects(IReadOnlyDictionary<string, string> effects)
        {
            var printed = CreateDefault();
            return new DuelCardCatalog(printed.Cards, printed.m_artIds, printed.m_source, printed.BanlistFingerprint,
                printed.Recipes, effects);
        }

        static Dictionary<string, string> ReadTable(byte[] bytes)
        {
            var table = BinaryTable.Decode(bytes);
            int id = table.Column("CardId", "string"), value = table.Column("Definition", "string");
            return table.Rows.ToDictionary(row => (string)row[id], row => (string)row[value], StringComparer.Ordinal);
        }

        // This is the only production reader on Unity, server and private replay hosts.
        public static DuelCardCatalog FromTables(IReadOnlyDictionary<string, byte[]> files)
        {
            var rows = ReadTable(files["duel-catalog"]);
            var meta = JObject.Parse(rows["@catalog"]);
            rows.Remove("@catalog");
            var aliases = ((JObject)meta["aliases"]).Properties()
                .ToDictionary(p => p.Name, p => (string)p.Value, StringComparer.Ordinal);
            var definitions = rows.OrderBy(p => p.Key, StringComparer.Ordinal).Select(row =>
            {
                var c = JObject.Parse(row.Value);
                if (row.Key != (string)c["id"]) throw new FormatException("duel-catalog: " + row.Key);
                var descriptions = c["abilities"].Select(a => new CardAbilityDefinition((string)a[0], (string)a[1])).ToArray();
                return new CardDefinition(row.Key, (RuleCardKind)(int)c["kind"], (bool)c["normal"],
                    (int)c["level"], (int)c["attack"], (int?)c["defense"], (RuleMonsterType)(int)c["monsterType"],
                    (bool)c["tuner"], (int)c["attribute"], (int)c["race"], (int)c["rank"], (int)c["linkRating"],
                    (int)c["linkArrows"], (string)c["originalName"], (int)c["limit"], c["sets"].Values<int>().ToArray(),
                    (RuleSpellTrapType)(int)c["spellType"], (string)c["name"], (string)c["rules"], (string)c["material"],
                    (string)c["sourceUrl"], descriptions, (bool)c["canNormalSummon"], (string)c["japanese"], (string)c["english"]);
            }).ToArray();
            var materials = ReadTable(files["duel-summon"]);
            var extra = new HashSet<string>(definitions.Where(c => c.IsExtra).Select(c => c.CardId), StringComparer.Ordinal);
            if (!extra.IsSupersetOf(materials.Keys))
                throw new FormatException("Recipes must belong to extra deck cards: " + string.Join(", ", materials.Keys.Except(extra)));
            var recipes = new SummonRecipeCatalog(materials);
            var names = new HashSet<string>(definitions.Select(card => card.OriginalNameId), StringComparer.Ordinal);
            names.UnionWith(rows.Keys);
            foreach (var id in materials.Keys)
                if (recipes.TryGet(id, out var recipe) && !names.IsSupersetOf(recipe.NamedFusionMaterials))
                    throw new FormatException("Unknown named fusion material in recipe " + id);
            var catalog = new DuelCardCatalog(definitions, aliases, (string)meta["source"], (string)meta["banlist"],
                recipes, ReadTable(files["duel-effects"]));
            if (catalog.Fingerprint != (string)meta["fingerprint"])
                throw new FormatException("Duel catalog does not match the generated manifest");
            return catalog;
        }

        public static void Install(DuelCardCatalog snapshot) =>
            s_default = new Lazy<DuelCardCatalog>(() => snapshot);

        static DuelCardCatalog LoadHostCatalog()
        {
#if UNITY_EDITOR
            // Editor tools and EditMode are available before the game content session starts.
            var folder = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "Assets", "GameConfiguration");
#elif !UNITY_5_3_OR_NEWER
            var folder = System.IO.Path.Combine(AppContext.BaseDirectory, "GameConfig");
#else
            throw new InvalidOperationException("GameConfig/duel-effects has not been installed");
#endif
#if UNITY_EDITOR || !UNITY_5_3_OR_NEWER
            return FromTables(new[] { "duel-catalog", "duel-effects", "duel-summon" }.ToDictionary(
                key => key, key => System.IO.File.ReadAllBytes(System.IO.Path.Combine(folder, key + ".bytes"))));
#endif
        }
    }
}
