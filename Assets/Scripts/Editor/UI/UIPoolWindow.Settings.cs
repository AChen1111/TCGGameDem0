using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

public sealed partial class UIPoolWindow
{
    UIPoolSettings m_asset;
    UIPoolSettings m_draft;
    [SerializeField] string m_pending = "";
    ScrollView m_choices, m_edit;
    Label m_validation, m_capacity;
    TextField m_newKey, m_ruleSearch;
    Button m_save, m_reload;

    void CreateSettingsUI()
    {
        var root = rootVisualElement;
        m_asset = AssetDatabase.LoadAssetAtPath<UIPoolSettings>(UIPoolSettings.AssetPath);
        m_draft = Instantiate(m_asset);
        m_draft.hideFlags = HideFlags.HideAndDontSave;
        if (m_pending.Length > 0) JsonUtility.FromJsonOverwrite(m_pending, m_draft);
        m_choices = root.Q<ScrollView>("choices");
        m_edit = root.Q<ScrollView>("edit");
        m_validation = root.Q<Label>("validation");
        m_save = root.Q<Button>("save");
        m_save.clicked += SaveSettings;
        m_reload = root.Q<Button>("reload");
        m_reload.clicked += ReloadSettings;
        m_ruleSearch = root.Q<TextField>("ruleSearch");
        m_ruleSearch.RegisterValueChangedCallback(_ => BuildChoices());
        m_newKey = root.Q<TextField>("newKey");
        m_newKey.textEdition.placeholder = "预制体名";
        root.Q<Button>("add").clicked += AddKey;
        Undo.undoRedoPerformed += OnSettingsUndo;
        RebuildSettings();
    }

    void OnDisable()
    {
        EditorApplication.playModeStateChanged -= ModeChanged;
        Undo.undoRedoPerformed -= OnSettingsUndo;
        DestroyImmediate(m_draft);
    }

    void OnSettingsUndo()
    {
        if (m_pending.Length == 0) ReloadSettings();
    }

    static Button ActionButton(VisualElement parent, string title, Action click)
    {
        var button = new Button(click) { text = title };
        parent.Add(button);
        return button;
    }

    void RebuildSettings()
    {
        var limits = rootVisualElement.Q("limits");
        limits.Clear();
        Integer(limits, "总池名额", m_draft.maxPools, v => { m_draft.maxPools = v; Changed(); }).AddToClassList("global");
        Integer(limits, "无池历史上限", m_draft.historyLimit, v => { m_draft.historyLimit = v; Changed(); }).AddToClassList("global");
        m_capacity = Text(limits, "", "teal");
        BuildChoices();
        BuildEdit();
        ValidateSettings();
    }

    void BuildChoices()
    {
        m_choices.Clear();
        Choice("", "默认策略", "未单独设置的控件");
        var keys = Names.Keys.Union(m_draft.rules.Select(r => r.key))
            .Union(m_rows.Select(row => row.Key)).OrderBy(key => key, StringComparer.Ordinal);
        foreach (var key in keys)
        {
            if (!Matches(key, m_ruleSearch.value.Trim())) continue;
            var rule = m_draft.rules.Find(r => r.key == key);
            string mode = rule == null ? "默认" : rule.policy.mode switch
            {
                UIPoolMode.Pinned => "强制",
                UIPoolMode.NoCache => "不缓存",
                _ => "自动"
            };
            Choice(key, Title(key) + "    ·    " + mode, key);
        }
    }

    void Choice(string key, string title, string subtitle)
    {
        var button = ActionButton(m_choices, "", () =>
        {
            m_selected = key;
            foreach (var option in m_choices.Children())
                option.EnableInClassList("chosen", (string)option.userData == key);
            BuildEdit();
        });
        button.userData = key;
        button.tooltip = subtitle;
        button.AddToClassList("option");
        button.EnableInClassList("chosen", key == m_selected);
        Text(button, title, "cut");
        Text(button, subtitle, "sub", "cut");
    }

    void AddKey()
    {
        string key = m_newKey.value.Trim();
        if (key.Length == 0) { m_newKey.Focus(); return; }
        m_selected = key;
        m_newKey.SetValueWithoutNotify("");
        m_ruleSearch.SetValueWithoutNotify("");
        if (!m_draft.rules.Any(r => r.key == key))
        {
            m_draft.rules.Add(new UIPoolRule { key = key, policy = m_draft.defaults });
            Changed();
        }
        BuildChoices();
        BuildEdit();
    }

    void BuildEdit()
    {
        m_edit.Clear();
        bool global = m_selected.Length == 0;
        var rule = m_draft.rules.Find(r => r.key == m_selected);
        var header = Line(m_edit, "rule-line");
        Text(header, global ? "默认策略" : Title(m_selected), "rule-name", "space");
        if (!global)
        {
            ActionButton(header, "定位预制体", () => GoToPrefab(m_selected, false));
            ActionButton(header, "打开预览", () => GoToPrefab(m_selected, true));
        }
        if (!global && rule != null)
        {
            ActionButton(header, "使用默认", () =>
            {
                m_draft.rules.Remove(rule);
                if (!Names.ContainsKey(m_selected)) m_selected = "";
                Changed();
                BuildChoices();
                BuildEdit();
            });
        }
        Text(m_edit, global ? "适用于没有独立规则的控件" : m_selected, "key");
        if (!global && rule == null)
        {
            var inherit = Line(m_edit, "spaced");
            Text(inherit, "正在使用默认策略", "sub");
            ActionButton(inherit, "单独设置", () =>
            {
                m_newKey.SetValueWithoutNotify(m_selected);
                AddKey();
            });
            return;
        }

        var policy = global ? m_draft.defaults : rule.policy;
        void Apply()
        {
            if (global) m_draft.defaults = policy;
            else rule.policy = policy;
            Changed();
        }
        var modes = Line(m_edit, "spaced");
        void Mode(string text, UIPoolMode value)
        {
            var button = ActionButton(modes, text, () =>
            {
                policy.mode = value;
                Apply();
                BuildChoices();
                BuildEdit();
            });
            button.EnableInClassList("chosen", policy.mode == value);
        }
        Mode("自动管理", UIPoolMode.Automatic);
        if (!global) Mode("强制入池", UIPoolMode.Pinned);
        Mode("关闭缓存", UIPoolMode.NoCache);

        string description = policy.mode switch
        {
            UIPoolMode.Pinned => "启动时预留名额。空闲时逐次减半，使用过后保留最后一个实例。",
            UIPoolMode.NoCache => "窗口内仍可滚动复用。结束使用时直接释放，不占池名额。",
            _ => "首次使用进入观察期。在热窗口内再次借用，升级为热池。空闲缩至一个后回到观察期。"
        };
        Text(m_edit, description, "notice", "wrap");
        if (policy.mode == UIPoolMode.NoCache) return;
        Text(m_edit, "保留数量与时长", "heading", "spaced");
        var limits = Fields();
        if (policy.mode == UIPoolMode.Automatic)
        {
            Integer(limits, "观察上限", policy.observeLimit, v => { policy.observeLimit = v; Apply(); });
            Number(limits, "热窗口（秒）", policy.hotWindow, v => { policy.hotWindow = v; Apply(); });
            Number(limits, "过期时间（秒）", policy.idleTTL, v => { policy.idleTTL = v; Apply(); });
        }
        Integer(limits, "最大空闲数", policy.maxIdle, v => { policy.maxIdle = v; Apply(); });
        Text(m_edit, "循环列表按整行计数。单独借出的卡格、奖励等按实例计数。", "wrap", "sub");
        Text(m_edit, "自适应减半周期", "heading", "spaced");
        var timing = Fields();
        Integer(timing, "样本上限", policy.sampleLimit, v => { policy.sampleLimit = v; Apply(); });
        Number(timing, "余量倍数", policy.margin, v => { policy.margin = v; Apply(); });
        Number(timing, "最短（秒）", policy.minPeriod, v => { policy.minPeriod = v; Apply(); });
        Number(timing, "最长（秒）", policy.maxPeriod, v => { policy.maxPeriod = v; Apply(); });
        Number(timing, "初始周期（秒）", policy.defaultPeriod, v => { policy.defaultPeriod = v; Apply(); });
        Text(m_edit, "样本不足两段时使用初始周期。之后根据最短间隔、最近两次平均值和最长间隔估算，乘以余量并限制在周期范围内。", "wrap", "sub");
    }

    VisualElement Fields()
    {
        var fields = new VisualElement();
        fields.AddToClassList("fields");
        m_edit.Add(fields);
        return fields;
    }

    static IntegerField Integer(VisualElement parent, string title, int value, Action<int> write)
    {
        var field = new IntegerField(title) { value = value };
        field.RegisterValueChangedCallback(e => write(e.newValue));
        parent.Add(field);
        return field;
    }

    static void Number(VisualElement parent, string title, float value, Action<float> write)
    {
        var field = new FloatField(title) { value = value };
        field.RegisterValueChangedCallback(e => write(e.newValue));
        parent.Add(field);
    }

    void Changed()
    {
        m_pending = JsonUtility.ToJson(m_draft);
        ValidateSettings();
    }

    void ValidateSettings()
    {
        int reserved = m_draft.rules.Count(r => r.policy.mode == UIPoolMode.Pinned);
        m_capacity.text = $"已预留 {reserved}   ·   普通名额 {m_draft.maxPools - reserved}";
        bool pending = m_pending.Length > 0;
        m_reload.SetEnabled(pending);
        try
        {
            m_draft.Validate();
            m_validation.text = pending ? "有未保存的修改。保存后，下次创建 UIFrame 时生效。" : "配置已同步。修改仅影响下次创建的 UIFrame。";
            m_validation.RemoveFromClassList("bad");
            m_save.SetEnabled(pending);
        }
        catch (ArgumentException error)
        {
            m_validation.text = error.Message;
            m_validation.AddToClassList("bad");
            m_save.SetEnabled(false);
        }
    }

    void SaveSettings()
    {
        m_draft.Validate();
        Undo.RecordObject(m_asset, "修改 UI 对象池策略");
        JsonUtility.FromJsonOverwrite(m_pending, m_asset);
        EditorUtility.SetDirty(m_asset);
        AssetDatabase.SaveAssetIfDirty(m_asset);
        m_pending = "";
        ValidateSettings();
    }

    void ReloadSettings()
    {
        JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(m_asset), m_draft);
        m_pending = "";
        if (!Names.ContainsKey(m_selected) && !m_draft.rules.Any(r => r.key == m_selected)) m_selected = "";
        RebuildSettings();
    }
}
