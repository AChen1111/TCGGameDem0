using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AChen.Duel.Core;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

namespace AChen.CardAuthoring
{
    public sealed partial class CardAuthoringWindow
    {
        readonly Dictionary<string, bool> m_folds = new();

        void Effects()
        {
            var file = m_draft.effects;
            Header("能力清单    /    " + m_draft.Id + ".json");
            EditorGUILayout.HelpBox("一次发动对应一个能力。条件和代价在入连锁前处理，结算步骤依次执行。顺序变化不会重排效果编号。", MessageType.None);
            if (file.procedures.Length > 0)
                EditorGUILayout.HelpBox("本卡另有 " + file.procedures.Length + " 项专属召唤手续，见「召唤策略与素材」。手续不进入发动连锁。", MessageType.Info);
            Header("原子效果    " + file.programs.Length);
            for (int i = 0; i < file.programs.Length; i++) ProgramPanel(file, i);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("＋ 新建能力")) Navigation(() => AddProgram(NextId()));
                if (m_draft.CanActivatePersistent && !file.programs.Any(p => p.Id == m_draft.Id + ".0")
                    && GUILayout.Button("＋ 卡片发动"))
                {
                    ArrayUtility.Add(ref file.programs, new AtomProgram
                    {
                        Id = m_draft.Id + ".0",
                        Zones = m_draft.card.spellTrapType == "Field" ? new[] { "Hand", "Field" } : new[] { "Hand", "SpellTrap" },
                        Speed = m_draft.card.kind == "Trap" ? 2 : 1,
                        Actions = new[] { new AtomNode { Op = "ActivatePersistent" } }
                    });
                    Edited();
                }
                if (GUILayout.Button("从模板添加")) Navigation(ImportTemplate);
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(m_draft.text[2][1], EditorStyles.wordWrappedLabel);
        }

        string NextId()
        {
            var programs = m_draft.effects;
            var occupied = programs.procedures.Select(s => s.Id).Concat(programs.programs.Select(p => p.Id)).ToHashSet();
            occupied.Add(programs.policy.UniqueMonsterSetId);
            int next = 1;
            while (occupied.Contains(m_draft.Id + "." + next)) next++;
            CardDraft.Require(next <= CardDraft.EffectNumbers.Length, "卡面能力编号已用完，请先移除已有能力。");
            return m_draft.Id + "." + next;
        }

        void AddProgram(string id)
        {
            var zones = m_draft.card.kind == "Monster" ? new[] { "Monster", "ExtraMonster" } : new[] { "Hand", "SpellTrap" };
            ArrayUtility.Add(ref m_draft.effects.programs, new AtomProgram { Id = id, Zones = zones });
            m_folds[id] = true;
            Edited();
        }

        static void SaveTemplate(AtomProgram program)
        {
            string path = EditorUtility.SaveFilePanel("将能力另存为模板", "GameConfig", program.Id + ".template", "json");
            if (path.Length == 0) return;
            foreach (string folder in new[] { CardSourceStore.Cards, CardSourceStore.Effects, "GameConfig/Summon/", "GameConfig/Visuals/" })
                CardDraft.Require(!Path.GetFullPath(path).StartsWith(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase),
                    "模板请存放在卡库源目录之外。");
            File.WriteAllText(path, JsonConvert.SerializeObject(program, Formatting.Indented) + "\n");
        }

        void ImportTemplate()
        {
            string path = EditorUtility.OpenFilePanel("从能力模板添加", "GameConfig", "json");
            if (path.Length == 0) return;
            var program = JsonConvert.DeserializeObject<AtomProgram>(File.ReadAllText(path),
                new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error });
            CardDraft.Require(program.Id.Contains("."), "请选择从能力面板导出的模板文件。");
            AppendCopy(program);
        }

        void AppendCopy(AtomProgram copy)
        {
            CardDraft.Require(!copy.Id.EndsWith(".0", StringComparison.Ordinal), "卡片发动请使用「＋ 卡片发动」添加。");
            string nextId = NextId();
            copy.UsageKey = copy.UsageKey.Replace(copy.Id, nextId).Replace(copy.Id.Split('.')[0], m_draft.Id);
            foreach (var action in copy.Actions)
                if (action.Op is "GrantEffect" or "CopyEffect" or "RemoveEffect" && action.Program == copy.Id)
                    action.Program = nextId;
            copy.Id = nextId;
            ArrayUtility.Add(ref m_draft.effects.programs, copy);
            m_folds[copy.Id] = true;
            Edited();
        }

        bool Fold(string key, string label, bool expanded)
        {
            bool open = m_folds.TryGetValue(key, out bool value) ? value : expanded;
            m_folds[key] = EditorGUILayout.Foldout(open, new GUIContent(label, label), true, EditorStyles.foldoutHeader);
            return m_folds[key];
        }

        void ProgramPanel(AtomFile file, int index)
        {
            var p = file.programs[index];
            bool activation = p.Id == m_draft.Id + ".0";
            using var block = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            using (new EditorGUILayout.HorizontalScope())
            {
                bool open = Fold(p.Id, p.Id + "    " + (activation ? m_terms.Label("Actions", "ActivatePersistent")
                    : m_terms.Label("Kind", p.Kind)), index == 0);
                Reorder(file.programs, index);
                if (!activation && GUILayout.Button("模板", EditorStyles.miniButton, GUILayout.Width(46))) Execute(() => SaveTemplate(p));
                if (!activation && GUILayout.Button("复制", EditorStyles.miniButton, GUILayout.Width(46)))
                    Navigation(() => AppendCopy(JsonConvert.DeserializeObject<AtomProgram>(JsonConvert.SerializeObject(p))));
                if (GUILayout.Button("删除", EditorStyles.miniButton, GUILayout.Width(46)) &&
                    EditorUtility.DisplayDialog("删除能力", "删除 " + p.Id + " 后保留其他编号。请同步修改卡文。", "删除", "取消"))
                {
                    ArrayUtility.RemoveAt(ref file.programs, index);
                    Edited();
                }
                if (!open) return;
            }
            if (activation)
            {
                EditorGUILayout.HelpBox("这一步只负责将卡片表侧发动，不占用卡文编号。需单独发动的效果请添加为普通能力。", MessageType.None);
                return;
            }
            string kind = Choice("类型", p.Kind, AtomCompiler.Operations("Kind"), "Kind");
            if (kind != p.Kind)
            {
                p.Kind = kind;
                if (kind != "Triggered") { p.Trigger = ""; p.Mandatory = p.OptionalWhen = false; }
                if (kind == "Triggered") p.Trigger = AtomCompiler.Operations("Trigger").First();
                if (kind == "Continuous") { p.Limit = 0; p.RefundOnNegate = p.DamageStep = false; p.UsageKey = ""; }
                Edited();
            }

            p.Zones = SelectNames("来源区域", p.Zones, AtomCompiler.Operations("Zones"), "Zones");
            if (kind == "Triggered")
            {
                p.Trigger = Choice("触发事件", p.Trigger, AtomCompiler.Operations("Trigger"), "Trigger");
                p.Mandatory = EditorGUILayout.Toggle("强制发动", p.Mandatory);
                p.OptionalWhen = EditorGUILayout.Toggle("可选时点", p.OptionalWhen);
            }
            bool continuous = kind == "Continuous";
            if (!continuous)
            {
                p.Speed = EditorGUILayout.IntSlider("速度", p.Speed, 1, 3);
                p.DamageStep = EditorGUILayout.Toggle("允许伤害步骤", p.DamageStep);
                int limit = EditorGUILayout.IntField("每回合次数（0不限）", p.Limit);
                if (p.Limit != limit)
                {
                    p.Limit = limit;
                    if (limit == 0) { p.UsageKey = ""; p.RefundOnNegate = false; }
                }
                if (limit > 0)
                {
                    p.UsageKey = TermField("共享计次键", p.UsageKey, "Usage", "留空按当前能力编号计次。");
                    p.RefundOnNegate = EditorGUILayout.Toggle("发动无效退次数", p.RefundOnNegate);
                }
            }

            Nodes(p.Id, "Conditions", "条件", ref p.Conditions);
            if (!continuous || p.Costs.Length != 0 || p.Targets.Length != 0)
            {
                if (continuous) EditorGUILayout.HelpBox("切换为永续时需移除发动代价与发动对象。", MessageType.Warning);
                Nodes(p.Id, "Costs", "发动代价", ref p.Costs);
                Nodes(p.Id, "Targets", "发动对象", ref p.Targets);
            }
            Nodes(p.Id, continuous ? "Continuous" : "Actions", continuous ? "持续适用" : "结算步骤", ref p.Actions);
        }

        void Reorder<T>(T[] items, int index)
        {
            using (new EditorGUI.DisabledScope(index == 0))
                if (GUILayout.Button("↑", EditorStyles.miniButtonLeft, GUILayout.Width(25)))
                {
                    (items[index - 1], items[index]) = (items[index], items[index - 1]); Edited();
                }
            using (new EditorGUI.DisabledScope(index == items.Length - 1))
                if (GUILayout.Button("↓", EditorStyles.miniButtonRight, GUILayout.Width(25)))
                {
                    (items[index], items[index + 1]) = (items[index + 1], items[index]); Edited();
                }
        }

        void Nodes(string id, string section, string label, ref AtomNode[] nodes)
        {
            string key = id + "/" + section + "/";
            var ops = AtomCompiler.Operations(section);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(label + "    " + nodes.Length, EditorStyles.miniBoldLabel);
                using (new EditorGUI.DisabledScope(section == "Targets" && nodes.Length >= 1))
                    if (GUILayout.Button("＋ 添加", EditorStyles.miniButton, GUILayout.Width(70)))
                    {
                        m_folds[key + nodes.Length] = true;
                        ArrayUtility.Add(ref nodes, new AtomNode { Op = ops[0], Value = 1 });
                        Edited();
                    }
            }
            for (int i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i];
                using var row = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool open = Fold(key + i, (i + 1) + "    " + m_terms.Label(section, node.Op)
                        + "    " + m_terms.Label("Subject", node.Subject) + "    " + node.Value, false);
                    Reorder(nodes, i);
                    if (section != "Targets" && GUILayout.Button("复制", EditorStyles.miniButton, GUILayout.Width(46)))
                    {
                        ArrayUtility.Insert(ref nodes, i + 1, JsonConvert.DeserializeObject<AtomNode>(JsonConvert.SerializeObject(node)));
                        Edited();
                    }
                    if (GUILayout.Button("移除", EditorStyles.miniButton, GUILayout.Width(46)))
                    {
                        ArrayUtility.RemoveAt(ref nodes, i); Edited();
                    }
                    if (!open) continue;
                }
                node.Op = Choice("行为", node.Op, ops, section);
                node.Subject = Parameter("作用对象", node.Subject, "Subject");
                if (node.Op == "Mode")
                    node.Program = EditorGUILayout.TextField(new GUIContent("模式编号", "同一效果内的稳定选项标识"), node.Program);
                else if (node.Op is "GrantEffect" or "CopyEffect" or "RemoveEffect" || node.Program.Length > 0)
                    node.Program = EditorGUILayout.TextField(new GUIContent("目标效果编号", "例 22908820.2"), node.Program);
                node.Filter = Parameter(node.Op == "ChainAny" ? "连锁类别" : "筛选条件", node.Filter, CardTermTable.FilterSection(node.Op));
                node.Value = EditorGUILayout.IntField("数值 / 数量 / 倍率", node.Value);
                if (section is "Actions" or "Continuous")
                {
                    node.Condition = Parameter("前置结果", node.Condition, "Condition");
                    node.ValueFrom = Parameter("数值来源", node.ValueFrom, "ValueFrom");
                    node.Duration = Parameter("有效期限", node.Duration, "Duration");
                    node.Prompt = EditorGUILayout.TextField("选择提示", node.Prompt);
                }
                if (node.Op == "ChainAny")
                    EditorGUILayout.LabelField("用分号分隔可响应的效果类别，满足任一类别即可。", EditorStyles.wordWrappedMiniLabel);
                else if (CardTermTable.FilterSection(node.Op) == "Filter")
                    EditorGUILayout.LabelField("筛选示例  " + m_terms.Label("Filter", "Monster;Level=8"), EditorStyles.wordWrappedMiniLabel);
            }
        }

        string Parameter(string label, string value, string section)
        {
            var hints = section switch
            {
                "Method" => Methods,
                "Phase" => Enum.GetNames(typeof(DuelPhase)),
                "ChainCategory" => Enum.GetNames(typeof(EffectCategories)).Skip(1)
                    .Concat(AtomCompiler.Operations("Filter").Where(IsCategoryGroup)).ToArray(),
                "ChainFilter" => new[] { "Opponent", "Monster", "Spell", "BackRow", "Graveyard", "Other", "OtherName" },
                "Filter" => AtomCompiler.Operations("Filter").Where(term => !IsCategoryGroup(term)).ToArray(),
                _ => AtomCompiler.Operations(section)
            };
            int choice;
            string text;
            using (new EditorGUILayout.HorizontalScope())
            {
                text = TermField(label, value, section);
                var options = new[] { "选项", "清空" }.Concat(m_terms.Labels(section, hints)).ToArray();
                choice = EditorGUILayout.Popup(0, options, GUILayout.Width(66));
            }
            var display = m_terms.Label(section, text);
            if (display.Length > 30 && display != text)
                EditorGUILayout.LabelField(display, EditorStyles.wordWrappedMiniLabel);
            return choice switch { 0 => text, 1 => "", _ => hints[choice - 2] };
        }

        static bool IsCategoryGroup(string term) => term.Contains(';')
            && term.Split(';').All(part => Enum.TryParse<EffectCategories>(part, out _));

        // 自由输入字段始终用原文处理键盘、粘贴和选区。只有失焦后的绘制事件显示译文。
        string TermField(string label, string value, string section, string hint = "")
        {
            string control = "CardTerm_" + GUIUtility.GetControlID(FocusType.Passive);
            string display = m_terms.Label(section, value);
            bool preview = Event.current.type == EventType.Repaint && GUI.GetNameOfFocusedControl() != control;
            GUI.SetNextControlName(control);
            string text = EditorGUILayout.TextField(new GUIContent(label, hint.Length == 0 ? display : hint),
                preview ? display : value);
            return preview ? value : text;
        }
    }
}
