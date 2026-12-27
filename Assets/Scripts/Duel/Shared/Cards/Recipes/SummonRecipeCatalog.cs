using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AChen.Duel.Core
{
    /// <summary>加载时将素材条件翻译为内核值。游戏内只访问当前对局冻结的配方，不读取原始 JSON。</summary>
    public sealed class SummonRecipeCatalog
    {
        readonly Dictionary<string, SummonRecipe> m_recipes = new Dictionary<string, SummonRecipe>(StringComparer.Ordinal);
        public string Fingerprint { get; }
        public bool TryGet(string cardId, out SummonRecipe recipe) => m_recipes.TryGetValue(cardId, out recipe);

        public SummonRecipeCatalog(IReadOnlyDictionary<string, string> sources)
        {
            var inputs = new JArray();
            foreach (var item in sources.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                try
                {
                    var root = JObject.Parse(item.Value, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                    if (Id(root["cardId"]) != item.Key || root.Properties().Any(p =>
                            p.Name != "cardId" && p.Name != "namedFusionMaterials" && p.Name != "alternatives"))
                        throw new FormatException("配方卡号或字段错误");
                    var names = root.ContainsKey("namedFusionMaterials")
                        ? ((JArray)root["namedFusionMaterials"]).Select(Id).ToArray() : Array.Empty<string>();
                    if (names.Distinct(StringComparer.Ordinal).Count() != names.Length)
                        throw new FormatException("指定融合素材名称重复");
                    var branches = ArrayField(root["alternatives"]).Select(Branch).ToArray();
                    m_recipes.Add(item.Key, new SummonRecipe(names, branches));
                    inputs.Add(Canonical(root));
                }
                catch (Exception error) when (error is FormatException || error is JsonException || error is InvalidCastException
                    || error is OverflowException || error is ArgumentException)
                {
                    throw new FormatException("GameConfig/Summon/" + item.Key + ".json: " + error.Message, error);
                }
            }
            using var hash = SHA256.Create();
            var digest = hash.ComputeHash(Encoding.UTF8.GetBytes(inputs.ToString(Formatting.None)));
            Fingerprint = BitConverter.ToString(digest).Replace("-", "").ToLowerInvariant();
        }

        // 与导出器一致，忽略对象键顺序和空白，保留分支及素材顺序。
        static JToken Canonical(JToken value)
        {
            if (value is JObject obj)
                return new JObject(obj.Properties().OrderBy(p => p.Name, StringComparer.Ordinal)
                    .Select(p => new JProperty(p.Name, Canonical(p.Value))));
            if (value is JArray list) return new JArray(list.Select(Canonical));
            return value;
        }

        static JArray ArrayField(JToken value) => value is JArray array && array.Count > 0
            ? array : throw new FormatException("要求非空数组");

        static string Id(JToken value)
        {
            if (value?.Type != JTokenType.String || ((string)value).Length != 8
                || ((string)value).Any(c => c < '0' || c > '9')) throw new FormatException("需要八位卡号");
            return (string)value;
        }

        static int Number(JToken value, int min = 1, int max = int.MaxValue) =>
            value?.Type == JTokenType.Integer && (int)value >= min && (int)value <= max
                ? (int)value : throw new FormatException("数值超出范围: " + value);

        static bool Boolean(JToken value) => value.Type == JTokenType.Boolean
            ? (bool)value : throw new FormatException("需要布尔值: " + value);

        static MaterialPattern Branch(JToken input)
        {
            if (!(input is JObject data)) throw new FormatException("需要素材分支");
            int min = Number(data["min"]), max = Number(data["max"], 0);
            if (max != 0 && max < min || data.ContainsKey("anchor") != data.ContainsKey("others"))
                throw new FormatException("素材数量上下限错误或 anchor / others 未成对使用");
            var pattern = new MaterialPattern(min, max == 0 ? int.MaxValue : max);
            foreach (var field in data.Properties())
            {
                switch (field.Name)
                {
                    case "min": case "max": break;
                    case "all": pattern.All = Filter(field.Value); break;
                    case "anyOfEach": pattern.AnyOfEach = ArrayField(field.Value).Select(Filter).ToArray(); break;
                    case "anchor": pattern.Anchor = Filter(field.Value); break;
                    case "others": pattern.Others = Filter(field.Value); break;
                    case "distinctAttributes": pattern.DistinctAttributes = Boolean(field.Value); break;
                    case "distinctInstances": pattern.DistinctInstances = Boolean(field.Value); break;
                    case "matchTotalLevel": pattern.MatchTotalLevel = Boolean(field.Value); break;
                    default: throw new FormatException("未知配方字段 " + field.Name);
                }
            }
            return pattern;
        }

        static MaterialFilter Filter(JToken input)
        {
            if (!(input is JObject data) || !data.HasValues) throw new FormatException("需要非空的素材筛选条件");
            var filter = new MaterialFilter();
            foreach (var field in data.Properties())
            {
                var value = field.Value;
                switch (field.Name)
                {
                    case "level": filter.Level = Number(value); break;
                    case "minLevel": filter.MinLevel = Number(value); break;
                    case "maxLevel": filter.MaxLevel = Number(value); break;
                    case "rank": filter.Rank = Number(value); break;
                    case "setCode": filter.SetCode = Number(value, 1, 65535); break;
                    case "printedRace": filter.PrintedRace = Race(value); break;
                    case "currentRace": filter.CurrentRace = Race(value); break;
                    case "attribute": filter.Attribute = Attributes(value); break;
                    case "exceptAttribute": filter.ExceptAttribute = Attribute(value); break;
                    case "hasAttribute": filter.HasAttribute = Attributes(value).Aggregate(0, (bits, bit) => bits | bit); break;
                    case "monsterType":
                        var type = (string)value;
                        if (!Enum.IsDefined(typeof(RuleMonsterType), type) || type == "None")
                            throw new FormatException("怪兽类型错误 " + type);
                        filter.MonsterType = (RuleMonsterType)Enum.Parse(typeof(RuleMonsterType), type);
                        break;
                    case "currentNameId": filter.CurrentNameId = Id(value); break;
                    case "printedNormal": filter.PrintedNormal = Boolean(value); break;
                    case "currentNormal": filter.CurrentNormal = Boolean(value); break;
                    case "tuner": filter.Tuner = Boolean(value); break;
                    case "monsterOnly": filter.MonsterOnly = Boolean(value); break;
                    case "excludeSelf": filter.ExcludeSelf = Boolean(value); break;
                    default: throw new FormatException("未知素材筛选字段 " + field.Name);
                }
            }
            if (filter.MaxLevel > 0 && filter.MaxLevel < filter.MinLevel) throw new FormatException("等级范围错误");
            return filter;
        }

        static int[] Attributes(JToken value)
        {
            if (!(value is JArray)) return new[] { Attribute(value) };
            var result = ArrayField(value).Select(Attribute).ToArray();
            if (result.Distinct().Count() != result.Length) throw new FormatException("重复属性");
            return result;
        }

        static int Attribute(JToken value) => (string)value switch
        {
            "Earth" => 1, "Water" => 2, "Fire" => 4, "Wind" => 8, "Light" => 16,
            "Dark" => 32, "Divine" => 64, _ => throw new FormatException("未知属性 " + value)
        };

        static readonly string[] Races =
        {
            "Warrior", "Spellcaster", "Fairy", "Fiend", "Zombie", "Machine", "Aqua", "Pyro", "Rock", "WingedBeast",
            "Plant", "Insect", "Thunder", "Dragon", "Beast", "BeastWarrior", "Dinosaur", "Fish", "SeaSerpent",
            "Reptile", "Psychic", "DivineBeast", "CreatorGod", "Wyrm", "Cyberse", "Illusion"
        };

        static int Race(JToken value)
        {
            int index = Array.IndexOf(Races, (string)value);
            return index < 0 ? throw new FormatException("未知种族 " + value) : 1 << index;
        }
    }
}
