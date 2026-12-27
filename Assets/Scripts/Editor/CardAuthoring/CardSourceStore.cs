using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AChen.Duel.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AChen.CardAuthoring
{
    // JSON 使用字符串枚举。决斗引擎的位掩码、界面枚举和 CSV 都由同一个导出器转换。
    internal sealed class CardSource
    {
        public string cardId = "", kind = "Monster", frame = "Normal";
        public int level = 1;
        public string attribute = "Light", race = "Warrior";
        public int attack, defense;
        public string[] flags = Array.Empty<string>();
        public string spellTrapType = "None";
        public int[] setCodes = Array.Empty<int>();
        public string originalNameId = "";
        public int linkArrows;
        public bool canNormalSummon = true;
        public string japaneseName = "", officialSourceUrl = "", reviewStatus = "";
        public bool materialLine;
        [JsonIgnore] public bool Extra => frame is "Fusion" or "Synchro" or "Xyz" or "Link";
    }

    internal sealed class CardDraft
    {
        public CardSource card = new();
        public AtomFile effects = new();
        public string[][] text = Array.Empty<string[]>();
        public string[][] art = Array.Empty<string[]>();
        public string[][] pools = Array.Empty<string[]>();
        public CardCutinSpec[] cutins = Array.Empty<CardCutinSpec>();
        public JObject summon = new();
        public int limit = 3;
        public bool colorful, goldOutline;
        public string sourcePool = "";
        [JsonIgnore] public string Id => card.cardId;
        [JsonIgnore] public bool CanActivatePersistent => (card.kind == "Spell" || card.kind == "Trap")
            && (card.spellTrapType == "Continuous" || card.spellTrapType == "Field");
        internal const string EffectNumbers = "①②③④⑤⑥⑦⑧⑨⑩⑪⑫⑬⑭⑮⑯⑰⑱⑲⑳";
        [JsonIgnore] public IEnumerable<(string Pool, string Id)> Artwork =>
            new[] { (sourcePool, Id) }.Concat(art.Select(r => (r[2], r[1])));

        internal void Validate()
        {
            Require(ValidId(Id) && ValidId(card.originalNameId), "卡号和规则原名编号均为 8 位数字。");
            Require(text[0].Skip(1).All(n => !string.IsNullOrWhiteSpace(n)) && card.japaneseName.Trim().Length > 0, "请填写中、英、日卡名。");
            Require(text[2][1].Trim().Length > 0, "请填写中文卡文。");
            Require(card.level >= 0 && card.attack >= -1 && card.defense >= -1, "星级不能小于零，未知攻守用 -1。");
            Require(card.frame != "Normal" || !card.flags.Contains("Effect"), "通常怪兽不能带 Effect 标志。");
            Require(card.frame != "Effect" || card.flags.Contains("Effect"), "效果怪兽必须带 Effect 标志。");
            Require(card.frame is "Normal" or "Effect" || !card.canNormalSummon, "仅通常或效果怪兽允许通常召唤。");
            Require(card.frame != "Normal" || effects.programs.Length == 0, "要添加效果，请先将通常怪兽改为效果怪兽。");
            Require(card.setCodes.All(c => c >= 1 && c <= 65535) && card.setCodes.Distinct().Count() == card.setCodes.Length,
                "系列编号必须是互不重复的整数，范围为 1 到 65535。");
            Require((card.linkArrows & ~0x1ef) == 0, "连接箭头掩码无效。");
            effects.policy.Validate();
            if (summon.HasValues)
            {
                Require(card.Extra && (string)summon["cardId"] == Id, "专属素材配方仅适用于所属额外卡组怪兽。");
                _ = new SummonRecipeCatalog(new Dictionary<string, string> { [Id] = summon.ToString(Formatting.None) });
            }
            Require(pools.Select(p => p[0]).Distinct().Count() == pools.Length && pools.All(p => int.TryParse(p[2], out int w) && w > 0),
                "同一卡池只能配置一次，权重必须为正整数。");
            Require(art.All(a => ValidId(a[1])) && art.Select(a => a[1]).Distinct().Count() == art.Length, "异画编号必须是互不重复的 8 位数字。");
            foreach (var image in Artwork)
                foreach (var english in new[] { false, true })
                {
                    string path = ImagePath(image.Pool, image.Id, english);
                    Require(File.Exists(path), "找不到卡图 " + path);
                }
            foreach (var c in cutins)
                Require(c.skeleton.StartsWith("Assets/", StringComparison.Ordinal) && File.Exists(c.skeleton) && c.animation.Trim().Length > 0,
                    "请指定 Spine SkeletonData 资源和动画名。");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (effects.policy.UniqueMonsterSet > 0)
            {
                string policyId = effects.policy.UniqueMonsterSetId;
                Require(policyId.StartsWith(Id + ".", StringComparison.Ordinal)
                    && Regex.IsMatch(policyId.Substring(Id.Length + 1), @"^[A-Za-z0-9_-]+$"),
                    "系列入场限制需要本卡的稳定规则编号。");
                ids.Add(policyId);
            }
            Require(card.kind == "Monster" || effects.procedures.Length == 0, "专属召唤手续仅用于怪兽卡。");
            foreach (var procedure in effects.procedures)
            {
                procedure.Validate(Id);
                Require(ids.Add(procedure.Id), "重复规则编号 " + procedure.Id);
            }
            var numbered = Regex.Matches(text[2][1], "([" + EffectNumbers + "])：").Cast<Match>()
                .Select(m => Id + "." + (EffectNumbers.IndexOf(m.Groups[1].Value, StringComparison.Ordinal) + 1)).ToArray();
            Require(numbered.Distinct().Count() == numbered.Length, "中文卡文包含重复效果编号。");
            foreach (var program in effects.programs)
            {
                Require(ids.Add(program.Id), "同一效果只能由一个来源执行，重复编号 " + program.Id);
                // .0 只承载永续、场地卡本身的发动，不占用卡面上的效果序号。
                if (program.Id == Id + ".0")
                    Require(CanActivatePersistent && program.Kind == "Activated" && program.Actions.Length == 1
                        && program.Actions[0].Op == "ActivatePersistent", "编号 .0 仅允许永续或场地卡的卡片发动。");
                else
                    Require(numbered.Length == 0 ? program.Id == Id + ".1" : numbered.Contains(program.Id),
                        "请在多语言页的中文卡文中补充编号对应的效果描述 " + program.Id);
                AtomCompiler.Validate(Id, program);
            }
        }

        internal static string ImagePath(string pool, string id, bool english)
        {
            Require(CardPoolAddress.TryGetBagFolder(pool, out string folder), "未知卡图目录 " + pool);
            return "Assets/UI/Card/" + folder + (english ? "/en/" : "/") + id + ".jpg";
        }
        internal static bool ValidId(string id) => Regex.IsMatch(id, @"^[0-9]{8}$");
        internal static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidDataException(message);
        }
    }

    /// <summary>读写现有表。保留未编辑记录的换行、引号和顺序，包括多行卡文。</summary>
    internal sealed class CardSourceTable
    {
        readonly string m_path, m_original;
        readonly List<string[]> m_rows;
        readonly Dictionary<string[], string> m_raw = new();
        internal IEnumerable<string[]> Rows => m_rows.Skip(2);
        internal CardSourceTable(string table)
        {
            m_path = "TableData/" + table + ".csv";
            m_original = File.ReadAllText(m_path, Encoding.UTF8);
            m_rows = GameConfigCsvEditorParser.ReadFields(m_original).ToList();
            int pos = 0;
            foreach (var row in m_rows)
            {
                int start = pos;
                int lines = 1 + row.Sum(field => field.Count(c => c == '\n'));
                for (int i = 0; i < lines; i++)
                {
                    int end = m_original.IndexOf('\n', pos);
                    pos = end < 0 ? m_original.Length : end + 1;
                }
                m_raw.Add(row, m_original.Substring(start, pos - start).TrimEnd('\r', '\n'));
            }
        }

        internal void Replace(Func<string[], bool> match, IEnumerable<string[]> updated)
        {
            var rows = new Queue<string[]>(updated);
            for (int i = 2; i < m_rows.Count; i++)
            {
                if (!match(m_rows[i])) continue;
                if (rows.Count == 0) { m_rows.RemoveAt(i--); continue; }
                var row = rows.Dequeue();
                if (!m_rows[i].SequenceEqual(row)) m_rows[i] = row;
            }
            m_rows.AddRange(rows);
        }

        internal void Stage(IDictionary<string, string> changes)
        {
            string newline = m_original.Contains("\r\n") ? "\r\n" : "\n";
            string contents = string.Join(newline, m_rows.Select(row =>
                m_raw.TryGetValue(row, out var raw) ? raw : string.Join(",", row.Select(Quote))));
            if (m_original.EndsWith("\n", StringComparison.Ordinal)) contents += newline;
            if (contents != m_original) changes.Add(m_path, contents);
        }

        static string Quote(string field) => field.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0
            ? field : "\"" + field.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>每次保存重新打开数据源，检测当前卡外部修改，只提交本次编辑涉及的文件。</summary>
    internal sealed class CardSourceStore
    {
        internal const string Cards = "GameConfig/Cards/", Effects = "GameConfig/Effects/", Recipes = "GameConfig/Summon/";
        readonly CardSourceTable m_text = new("Translations"), m_all = new("all-cards"), m_art = new("card-art-variants"),
            m_pools = new("pool-entries"), m_limits = new("card-banlist"), m_materials = new("card-special-materials");
        readonly CardCutinSpec[] m_cutins = CardCutinCatalog.Read();
        internal readonly string[] Ids = Directory.GetFiles(Cards, "*.json").Select(Path.GetFileNameWithoutExtension).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        internal readonly Dictionary<string, string[]> Names;
        internal readonly string[] Sources, PoolKeys;
        static readonly JsonSerializerSettings Settings = new() { MissingMemberHandling = MissingMemberHandling.Error };

        public CardSourceStore()
        {
            Names = m_text.Rows.Where(r => Regex.IsMatch(r[0], @"^card\.[0-9]{8}\.name$"))
                .ToDictionary(r => r[0].Split('.')[1], r => r);
            Sources = m_all.Rows.Select(r => r[1]).Concat(m_art.Rows.Select(r => r[2])).Distinct().OrderBy(x => x).ToArray();
            PoolKeys = new CardSourceTable("card-packs").Rows.Select(r => r[3]).Where(k => k != "CardAll").Distinct().OrderBy(x => x).ToArray();
        }
        static string[] Keys(string id) => new[] { "card." + id + ".name", "card." + id + ".types", "card." + id + ".desc" };
        static T ReadJson<T>(string path)
        {
            var document = JObject.Parse(File.ReadAllText(path), new JsonLoadSettings
                { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            return document.ToObject<T>(JsonSerializer.Create(Settings));
        }
        static string Pretty(object value) => JsonConvert.SerializeObject(value, Formatting.Indented).Replace("\r\n", "\n") + "\n";
        static bool Diff(object before, object after) => JsonConvert.SerializeObject(before) != JsonConvert.SerializeObject(after);

        internal CardDraft Read(string id)
        {
            var materials = m_materials.Rows.Where(r => r[0] == id).ToArray();
            string recipe = Recipes + id + ".json";
            return new CardDraft
            {
                card = ReadJson<CardSource>(Cards + id + ".json"),
                effects = ReadJson<AtomFile>(Effects + id + ".json"),
                summon = File.Exists(recipe) ? ReadJson<JObject>(recipe) : new JObject(),
                text = Keys(id).Select(key => m_text.Rows.Single(r => r[0] == key).ToArray()).ToArray(),
                art = m_art.Rows.Where(r => r[0] == id).Select(r => r.ToArray()).ToArray(),
                pools = m_pools.Rows.Where(r => r[1] == id).Select(r => r.ToArray()).ToArray(),
                limit = m_limits.Rows.Where(r => r[0] == id).Select(r => int.Parse(r[1])).DefaultIfEmpty(3).Single(),
                colorful = materials.Any(r => bool.Parse(r[1])),
                goldOutline = materials.Any(r => bool.Parse(r[2])),
                sourcePool = m_all.Rows.Single(r => r[0] == id)[1],
                cutins = m_cutins.Where(s => s.cardId == id).ToArray()
            };
        }

        internal CardDraft Create(string id, string copyFrom)
        {
            CardDraft.Require(CardDraft.ValidId(id) && !Ids.Contains(id) && !m_art.Rows.Any(r => r[1] == id)
                && !File.Exists(Effects + id + ".json"), "请输入未使用的 8 位卡号。");
            var draft = copyFrom.Length > 0 ? Read(copyFrom) : new CardDraft
            {
                sourcePool = Sources[0],
                text = Keys(id).Select(key => new[] { key, "", "" }).ToArray()
            };
            draft.card.cardId = draft.card.originalNameId = id;
            if (draft.summon.HasValues) draft.summon["cardId"] = id;
            draft.card.officialSourceUrl = draft.card.reviewStatus = "";
            // 保留已编排的专属召唤和入场限制，换用新卡号。筛选目标仍然可以引用其他原卡。
            foreach (var procedure in draft.effects.procedures)
                procedure.Id = id + procedure.Id.Substring(copyFrom.Length);
            var policy = draft.effects.policy;
            if (policy.UniqueMonsterSet > 0)
                policy.UniqueMonsterSetId = id + policy.UniqueMonsterSetId.Substring(copyFrom.Length);
            foreach (var program in draft.effects.programs)
            {
                program.Id = id + program.Id.Substring(copyFrom.Length);
                program.UsageKey = program.UsageKey.Replace(copyFrom, id);
                foreach (var action in program.Actions.Where(a => a.Op is "GrantEffect" or "CopyEffect" or "RemoveEffect"))
                    if (action.Program.StartsWith(copyFrom + ".", StringComparison.Ordinal))
                        action.Program = id + action.Program.Substring(copyFrom.Length);
            }
            for (int i = 0; i < draft.text.Length; i++) draft.text[i][0] = Keys(id)[i];
            draft.cutins = Array.Empty<CardCutinSpec>();
            draft.art = draft.pools = Array.Empty<string[]>();
            draft.limit = 3;
            return draft;
        }

        internal void Validate(CardDraft draft)
        {
            draft.Validate();
            foreach (var image in draft.art)
                CardDraft.Require(image[1] != draft.Id && !Ids.Contains(image[1]) && !m_art.Rows.Any(r => r[1] == image[1] && r[0] != draft.Id),
                    "该异画编号已被占用 " + image[1]);
        }

        internal void Save(CardDraft draft, string baseline)
        {
            Validate(draft);
            string id = draft.Id;
            bool creating = baseline.Length == 0;
            CardDraft.Require(creating == !Ids.Contains(id), "其他编辑已更改卡号，请重新载入。");
            if (creating) CardDraft.Require(!m_art.Rows.Any(r => r[1] == id) && !File.Exists(Effects + id + ".json")
                && !File.Exists(Recipes + id + ".json"), "卡号已被其他配置占用，请重新载入。");
            var before = creating ? new CardDraft() : Read(id);
            CardDraft.Require(creating || baseline == JsonConvert.SerializeObject(before), "当前卡的源文件已被其他编辑修改，请重新载入。");

            var changes = new Dictionary<string, string>();
            if (creating || Diff(before.card, draft.card)) changes.Add(Cards + id + ".json", Pretty(draft.card));
            if (creating || Diff(before.effects, draft.effects)) changes.Add(Effects + id + ".json", Pretty(draft.effects));
            if (Diff(before.summon, draft.summon) && draft.summon.HasValues)
                changes.Add(Recipes + id + ".json", Pretty(draft.summon));
            foreach (var row in draft.text) m_text.Replace(r => r[0] == row[0], new[] { row });
            m_all.Replace(r => r[0] == id, new[] { new[] { id, draft.sourcePool } });
            m_art.Replace(r => r[0] == id, draft.art);
            m_pools.Replace(r => r[1] == id, draft.pools);
            if (before.limit != draft.limit)
                m_limits.Replace(r => r[0] == id, draft.limit == 3 ? Array.Empty<string[]>() : new[] { new[] { id, draft.limit.ToString() } });
            if (before.colorful != draft.colorful || before.goldOutline != draft.goldOutline)
                m_materials.Replace(r => r[0] == id, draft.colorful || draft.goldOutline
                    ? new[] { new[] { id, draft.colorful.ToString(), draft.goldOutline.ToString() } } : Array.Empty<string[]>());
            foreach (var table in new[] { m_all, m_limits, m_art, m_pools, m_text, m_materials }) table.Stage(changes);

            string recipePath = Recipes + id + ".json";
            bool deleteRecipe = before.summon.HasValues && !draft.summon.HasValues;
            bool changeAnimation = Diff(before.cutins, draft.cutins);
            var modified = changes.Keys.ToList();
            if (deleteRecipe) modified.Add(recipePath);
            if (changeAnimation) modified.Add("GameConfig/Visuals/BattleCutins.json");
            var backups = modified.Where(File.Exists).ToDictionary(path => path, File.ReadAllBytes);
            try
            {
                if (deleteRecipe) File.Delete(recipePath);
                foreach (var item in changes) File.WriteAllText(item.Key, item.Value, new UTF8Encoding(false));
                if (changeAnimation)
                    CardCutinCatalog.Save(m_cutins.Where(s => s.cardId != id).Concat(draft.cutins).OrderBy(s => s.cardId).ToArray());
            }
            catch
            {
                foreach (var path in modified)
                    if (backups.TryGetValue(path, out var bytes)) File.WriteAllBytes(path, bytes);
                    else File.Delete(path);
                throw;
            }
        }
    }
}
