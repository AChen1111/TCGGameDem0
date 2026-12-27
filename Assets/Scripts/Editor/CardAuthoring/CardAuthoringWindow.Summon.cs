using System;
using System.Linq;
using AChen.Duel.Core;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace AChen.CardAuthoring
{
    public sealed partial class CardAuthoringWindow
    {
        static readonly string[] Filters =
        {
            "level", "minLevel", "maxLevel", "rank", "setCode", "currentNameId", "monsterType",
            "currentRace", "printedRace", "attribute", "hasAttribute", "exceptAttribute", "tuner",
            "currentNormal", "printedNormal", "excludeSelf", "monsterOnly"
        };
        static readonly string[] Attributes = Enum.GetNames(typeof(CardAttribute)).Skip(1).ToArray();
        static readonly string[] Races = Enum.GetNames(typeof(CardRace)).Skip(1).ToArray();
        static JObject NewBranch() => new() { ["min"] = 2, ["max"] = 2 };
        static JObject AllMonsters() => new() { ["monsterOnly"] = true };

        static readonly string[] Methods = Enum.GetNames(typeof(SummonMethod));
        static readonly string[] MaterialTypes = Enum.GetNames(typeof(RuleMonsterType))
            .Where(type => type != nameof(RuleMonsterType.None)).ToArray();
        static readonly string[] ContactZones = { "Graveyard", "Deck", "Banished" };
        static readonly string[] ProcedureOps = SummonProcedure.Operations();

        string[] SelectNames(string label, string[] values, string[] choices, string group)
        {
            int mask = 0;
            for (int i = 0; i < choices.Length; i++)
                if (values.Contains(choices[i])) mask |= 1 << i;
            int next = EditorGUILayout.MaskField(label, mask, m_terms.Labels(group, choices));
            if (values.Length > 1)
                EditorGUILayout.LabelField(string.Join("、", m_terms.Labels(group, values)), EditorStyles.wordWrappedMiniLabel);
            return next == mask ? values : choices.Where((_, i) => (next & (1 << i)) != 0).ToArray();
        }

        void PolicyPanel()
        {
            Header("召唤策略");
            var p = m_draft.effects.policy;
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            EditorGUILayout.HelpBox("允许方式留空表示不额外限制。素材限制决定此卡不能用作哪些目标怪兽的素材。", MessageType.None);
            var methods = SelectNames("允许召唤方式", p.AllowedMethods, Methods, "Method");
            if (methods.Length == 0 && p.AllowedMethods.Length > 0) p.MethodsOnlyFromExtra = p.AllowProperRevival = false;
            p.AllowedMethods = methods;
            using (new EditorGUI.DisabledScope(p.AllowedMethods.Length == 0))
            {
                p.MethodsOnlyFromExtra = EditorGUILayout.Toggle("仅限制额外出场", p.MethodsOnlyFromExtra);
                p.AllowProperRevival = EditorGUILayout.Toggle("正规出场后可复活", p.AllowProperRevival);
            }
            p.OncePerTurn = EditorGUILayout.Toggle("每回合限一次特召", p.OncePerTurn);
            p.BlockEffectSpecialSummon = EditorGUILayout.Toggle("禁止效果特殊召唤", p.BlockEffectSpecialSummon);
            p.ForbiddenMaterialFor = SelectNames("禁止用作素材", p.ForbiddenMaterialFor, MaterialTypes, "CardFrame");
            p.SuppressModifiersWhenNegated = EditorGUILayout.Toggle("无效时失去召唤加成", p.SuppressModifiersWhenNegated);
            p.ContactDestination = Choice("接触融合素材去向", p.ContactDestination, ContactZones, "Zones");
            int set = EditorGUILayout.IntField(new GUIContent("场上仅限一只", "填系列编号，0 表示不限制。"), p.UniqueMonsterSet);
            if (set != p.UniqueMonsterSet)
            {
                if (set == 0) p.UniqueMonsterSetId = "";
                else if (p.UniqueMonsterSet == 0) p.UniqueMonsterSetId = m_draft.Id + ".unique";
                p.UniqueMonsterSet = set;
            }
            if (set != 0) p.UniqueMonsterSetId = EditorGUILayout.TextField("入场限制规则编号", p.UniqueMonsterSetId);
            try { p.Validate(); }
            catch (FormatException error) { EditorGUILayout.HelpBox(error.Message, MessageType.Error); }
        }

        string NextProcedureId()
        {
            var file = m_draft.effects;
            var taken = file.procedures.Select(p => p.Id).Concat(file.programs.Select(p => p.Id)).ToHashSet();
            taken.Add(file.policy.UniqueMonsterSetId);
            int index = 1;
            while (taken.Contains(m_draft.Id + ".procedure" + index)) index++;
            return m_draft.Id + ".procedure" + index;
        }

        void Procedures()
        {
            var file = m_draft.effects;
            Header("专属召唤手续    /    " + file.procedures.Length);
            EditorGUILayout.HelpBox("手续影响可用召唤动作。若对应卡文编号，规则编号可填写卡号加编号，例如 55063751.1。", MessageType.None);
            for (int i = 0; i < file.procedures.Length; i++)
            {
                var rule = file.procedures[i];
                using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(rule.Id + "    " + m_terms.Label("Procedure", rule.Op), EditorStyles.boldLabel);
                    Reorder(file.procedures, i);
                    if (GUILayout.Button("复制", EditorStyles.miniButton, GUILayout.Width(46)))
                    {
                        var copy = JObject.FromObject(rule).ToObject<SummonProcedure>();
                        copy.Id = NextProcedureId();
                        ArrayUtility.Insert(ref file.procedures, i + 1, copy);
                        Edited();
                    }
                    if (GUILayout.Button("移除", EditorStyles.miniButton, GUILayout.Width(46)))
                    {
                        ArrayUtility.RemoveAt(ref file.procedures, i);
                        Edited();
                    }
                }
                rule.Id = EditorGUILayout.TextField("规则编号", rule.Id);
                int current = Array.IndexOf(ProcedureOps, rule.Op);
                int choice = EditorGUILayout.Popup("召唤方式", current, m_terms.Labels("Procedure", ProcedureOps));
                if (choice != current)
                {
                    rule.Op = ProcedureOps[choice];
                    rule.Filter = "";
                    rule.SetCode = rule.Op is "TributeOpponent" or "OpponentHasSet" ? 1 : 0;
                    rule.RequireOpponentExtraWindow = rule.LockFurtherSummons = false;
                }
                if (rule.Op is "TributeOpponent" or "OpponentHasSet")
                    rule.SetCode = EditorGUILayout.IntField("系列编号", rule.SetCode);
                if (rule.Op != "OpponentHasSet")
                    rule.Filter = Parameter("筛选条件", rule.Filter, "Filter");
                rule.OncePerTurn = EditorGUILayout.Toggle("每回合一次", rule.OncePerTurn);
                if (rule.Op == "OverlayHighest")
                {
                    rule.RequireOpponentExtraWindow = EditorGUILayout.Toggle("要求对方额外召唤时点", rule.RequireOpponentExtraWindow);
                    rule.LockFurtherSummons = EditorGUILayout.Toggle("限制后续召唤", rule.LockFurtherSummons);
                }
                try { rule.Validate(m_draft.Id); }
                catch (FormatException error) { EditorGUILayout.HelpBox(error.Message, MessageType.Error); }
            }
            using (new EditorGUI.DisabledScope(m_draft.card.kind != "Monster"))
                if (GUILayout.Button("＋ 添加专属召唤手续"))
                {
                    ArrayUtility.Add(ref file.procedures, new SummonProcedure { Id = NextProcedureId(), Op = ProcedureOps[0] });
                    Edited();
                }
        }

        void Summon()
        {
            PolicyPanel();
            Procedures();
            var recipe = m_draft.summon;
            Header("专属素材配方    /    " + m_draft.Id);
            if (!recipe.HasValues)
            {
                if (!m_draft.card.Extra)
                {
                    EditorGUILayout.HelpBox("融合、同调、超量和连接怪兽可编辑素材配方。", MessageType.Info);
                    return;
                }
                if (GUILayout.Button("＋ 为这张卡配置素材"))
                {
                    recipe["cardId"] = m_draft.Id;
                    recipe["namedFusionMaterials"] = new JArray();
                    recipe["alternatives"] = new JArray(NewBranch());
                    Edited();
                }
                return;
            }
            if (GUILayout.Button("移除专属配方") && EditorUtility.DisplayDialog("移除素材配方",
                "保存后将移除这张卡的素材配方。", "移除", "取消"))
            {
                recipe.RemoveAll(); Edited();
            }
            Header("指定融合素材的原名编号");
            var named = (JArray)recipe["namedFusionMaterials"];
            for (int i = 0; i < named.Count; i++)
            {
                using var line = new EditorGUILayout.HorizontalScope();
                named[i] = EditorGUILayout.TextField((string)named[i]);
                if (GUILayout.Button("移除", GUILayout.Width(52))) { named.RemoveAt(i); Edited(); }
            }
            if (GUILayout.Button("＋ 指定素材")) { named.Add(""); Edited(); }
            Header("允许的组合");
            EditorGUILayout.HelpBox("组合之间满足任意一项即可。同一组内的条件全部生效，上限 0 代表不限。", MessageType.None);
            var options = (JArray)recipe["alternatives"];
            for (int i = 0; i < options.Count; i++)
            {
                var rule = (JObject)options[i];
                using var block = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool open = Fold("recipe/" + i, "组合 " + (i + 1), true);
                    using (new EditorGUI.DisabledScope(options.Count == 1))
                        if (GUILayout.Button("移除", GUILayout.Width(52))) { options.RemoveAt(i); Edited(); }
                    if (!open) continue;
                }
                rule["min"] = EditorGUILayout.IntField("最少张数", (int)rule["min"]);
                rule["max"] = EditorGUILayout.IntField("最多张数", (int)rule["max"]);
                Switch(rule, "属性互异", "distinctAttributes");
                Switch(rule, "实例互异", "distinctInstances");
                Switch(rule, "等级之和等于目标", "matchTotalLevel");
                Header("必须全部满足");
                if (rule.ContainsKey("all")) FilterGroup((JObject)rule["all"], "共同筛选", () => rule.Remove("all"));
                else if (GUILayout.Button("＋ 共同筛选")) { rule["all"] = AllMonsters(); Edited(); }
                Header("每项至少存在一张，可重合");
                if (rule.ContainsKey("anyOfEach"))
                {
                    var groups = (JArray)rule["anyOfEach"];
                    foreach (var item in groups.ToArray())
                        FilterGroup((JObject)item, "存在性筛选", () =>
                        {
                            item.Remove();
                            if (groups.Count == 0) rule.Remove("anyOfEach");
                        });
                }
                if (GUILayout.Button("＋ 一项存在性筛选"))
                {
                    if (!rule.ContainsKey("anyOfEach")) rule["anyOfEach"] = new JArray();
                    ((JArray)rule["anyOfEach"]).Add(AllMonsters()); Edited();
                }
                Header("指定一张主素材和其余素材");
                if (rule.ContainsKey("anchor"))
                {
                    void RemovePair() { rule.Remove("anchor"); rule.Remove("others"); }
                    FilterGroup((JObject)rule["anchor"], "主素材", RemovePair);
                    FilterGroup((JObject)rule["others"], "其他素材", RemovePair);
                }
                else if (GUILayout.Button("＋ 主素材与其他素材"))
                {
                    rule["anchor"] = AllMonsters(); rule["others"] = AllMonsters(); Edited();
                }
            }
            if (GUILayout.Button("＋ 另一种组合")) { options.Add(NewBranch()); Edited(); }
        }

        static void Switch(JObject rule, string label, string key)
        {
            bool before = rule.Value<bool>(key);
            if (EditorGUILayout.Toggle(label, before) == before) return;
            if (before) rule.Remove(key); else rule[key] = true;
        }

        void FilterGroup(JObject group, string title, Action remove)
        {
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(title);
                if (GUILayout.Button("移除整组", EditorStyles.miniButton, GUILayout.Width(85))) { remove(); Edited(); }
            }
            foreach (string key in Filters.Where(group.ContainsKey))
            {
                using var line = new EditorGUILayout.HorizontalScope();
                using var fieldWidth = new LabelSize(210);
                string label = m_terms.Label("MaterialFilter", key);
                var value = group[key];
                switch (key)
                {
                    case "currentNameId": group[key] = EditorGUILayout.TextField(label, (string)value); break;
                    case "monsterType": group[key] = Choice(label, (string)value, MonsterFrames, "CardFrame"); break;
                    case "printedRace":
                    case "currentRace": group[key] = Choice(label, (string)value, Races, "CardRace"); break;
                    case "exceptAttribute": group[key] = Choice(label, (string)value, Attributes, "CardAttribute"); break;
                    case "hasAttribute":
                    case "attribute":
                        var selected = value is JArray list ? list.Values<string>().ToArray() : new[] { (string)value };
                        int bits = selected.Sum(x => 1 << Array.IndexOf(Attributes, x));
                        int next = EditorGUILayout.MaskField(label, bits, m_terms.Labels("CardAttribute", Attributes));
                        if (next != bits) group[key] = new JArray(Attributes.Where((_, i) => (next & (1 << i)) != 0));
                        break;
                    default:
                        if (value.Type == JTokenType.Boolean) group[key] = EditorGUILayout.Toggle(label, (bool)value);
                        else group[key] = EditorGUILayout.IntField(label, (int)value);
                        break;
                }
                using (new EditorGUI.DisabledScope(group.Count == 1))
                    if (GUILayout.Button("移除", GUILayout.Width(52))) { group.Remove(key); Edited(); }
            }

            var available = Filters.Where(f => !group.ContainsKey(f)).ToArray();
            int added = EditorGUILayout.Popup(0, new[] { "＋ 增加筛选条件" }.Concat(m_terms.Labels("MaterialFilter", available)).ToArray());
            if (added == 0) return;
            string name = available[added - 1];
            group[name] = name switch
            {
                "currentNameId" => (JToken)m_draft.Id,
                "monsterType" => MonsterFrames[0],
                "printedRace" or "currentRace" => Races[0],
                "attribute" or "hasAttribute" or "exceptAttribute" => Attributes[0],
                "level" or "maxLevel" or "minLevel" or "rank" or "setCode" => 1,
                _ => true
            };
            Edited();
        }
    }
}
