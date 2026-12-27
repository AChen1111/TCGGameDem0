using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Snapshot = UIPoolManager.Snapshot;
using PoolEvent = UIPoolManager.PoolEvent;

/// <summary>只读运行时快照。策略草稿通过校验后写入共用的配置资产。</summary>
public sealed partial class UIPoolWindow : EditorWindow
{
    const string Layout = "Assets/Scripts/Editor/UI/UIPoolWindow.uxml";
    static readonly Dictionary<string, string> Names = new()
    {
        ["AvatarShopItemRowPrefab"] = "商城头像与头像框",
        ["WallpaperShopItemRowPrefab"] = "商城壁纸",
        ["CardPackRowPrefab"] = "商城卡包",
        ["CardPreviewRowPrefab"] = "卡包预览",
        ["CardWorkshopRow"] = "卡牌工坊",
        ["DeckCardRow"] = "组卡候选行",
        ["DeckPlacedCardCell"] = "主卡组与额外卡组",
        ["DragCard"] = "放卡动画",
        ["DeckListItem"] = "卡组列表",
        ["ProfileCosmeticRow"] = "个人资料外观",
        ["GiftApplyRowPrefab"] = "收件箱奖励",
        ["FriendApplyRowPrefab"] = "收件箱申请",
        ["FriendRowPrefab"] = "好友与搜索",
        ["DuelLobbyRow"] = "大厅房间与回放",
        ["ActivityListItem"] = "活动列表",
        ["ActivityRewardItem"] = "活动奖励",
        ["BattleCardRow"] = "区域卡牌列表",
        ["BattleSelectionItem"] = "区域浏览与选卡"
    };

    readonly List<Snapshot> m_rows = new();
    readonly List<PoolEvent> m_events = new();
    readonly Queue<(double t, int active, int free)> m_samples = new();
    [SerializeField] bool m_configuring;
    [SerializeField] string m_selected = "";
    UIFrame m_frame;
    VisualElement m_chart;
    ScrollView m_table, m_log;
    Label m_status, m_hint;
    bool m_frozen;
    double m_now;
    int m_max;
    string m_filter = "";

    [MenuItem("Tools/UI/对象池管理", priority = 30)]
    [MenuItem("Window/TCG/UI 对象池")]
    public static void Open()
    {
        var window = GetWindow<UIPoolWindow>("UI 对象池");
        window.minSize = new Vector2(820, 580);
        window.Show();
    }

    void CreateGUI()
    {
        var root = rootVisualElement;
        root.Clear();
        AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Layout).CloneTree(root);
        m_chart = root.Q("chart");
        m_chart.generateVisualContent += PaintChart;
        m_table = root.Q<ScrollView>("rows");
        m_log = root.Q<ScrollView>("events");
        m_status = root.Q<Label>("source");
        m_hint = root.Q<Label>("hint");
        root.Q<Button>("monitorTab").clicked += () => ShowConfig(false);
        root.Q<Button>("rulesTab").clicked += () => ShowConfig(true);
        root.Q<Button>("locate").clicked += () => EditorGUIUtility.PingObject(m_asset);
        root.Q<TextField>("search").RegisterValueChangedCallback(e =>
        {
            m_filter = e.newValue.Trim();
            RefreshTables();
        });
        var freeze = root.Q<Button>("freeze");
        freeze.clicked += () =>
        {
            m_frozen = !m_frozen;
            freeze.text = m_frozen ? "继续采样" : "暂停采样";
            m_status.text = m_frozen ? "采样已暂停，游戏继续运行" : "";
            if (!m_frozen) Sample();
        };
        CreateSettingsUI();
        CreateResourceUI();
        EditorApplication.playModeStateChanged += ModeChanged;
        ShowConfig(!m_showResources && (m_configuring || !EditorApplication.isPlaying), m_showResources);
        Sample();
        root.Q("poolRoot").schedule.Execute(Sample).Every(250);
    }

    void ModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode) ShowConfig(false, m_showResources);
        if (state == PlayModeStateChange.EnteredEditMode)
        {
            m_frozen = false;
            rootVisualElement.Q<Button>("freeze").text = "暂停采样";
            ShowConfig(!m_showResources, m_showResources);
        }
    }

    void ShowConfig(bool configuring, bool resources = false)
    {
        m_showResources = resources;
        rootVisualElement.Q("resources").EnableInClassList("hide", !resources);
        rootVisualElement.Q("resourcesTab").EnableInClassList("chosen", resources);
        if (resources) SampleResources();
        else ClearResourceTable();
        m_configuring = configuring;
        rootVisualElement.Q("rules").EnableInClassList("hide", !configuring);
        rootVisualElement.Q("monitor").EnableInClassList("hide", configuring || resources);
        rootVisualElement.Q("rulesTab").EnableInClassList("chosen", configuring);
        rootVisualElement.Q("monitorTab").EnableInClassList("chosen", !configuring && !resources);
    }

    static string Title(string key) => Names.TryGetValue(key, out var title) ? title : key;
    static bool Matches(string key, string filter) =>
        key.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
        Title(key).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;

    static string State(Snapshot row)
    {
        if (row.Policy.mode == UIPoolMode.NoCache) return "不缓存";
        string state = row.State switch
        {
            UIPoolState.Pinned => "强制",
            UIPoolState.Hot => "热",
            _ => "观察"
        };
        return row.Resident ? state : state + "·无池";
    }

    void Sample()
    {
        if (m_showResources)
        {
            if (EditorApplication.timeSinceStartup >= m_nextResourceSample) SampleResources();
            return;
        }
        if (m_frozen) return;
        if (EditorApplication.isPlaying && !m_frame)
        {
            m_frame = FindAnyObjectByType<UIFrame>();
            if (m_frame) m_samples.Clear();
        }
        var root = rootVisualElement;
        if (!EditorApplication.isPlaying || !m_frame)
        {
            m_status.text = EditorApplication.isPlaying ? "等待 UIFrame" : "编辑模式";
            root.Q<Button>("freeze").SetEnabled(false);
            m_hint.text = "在运行模式中打开商城、组卡或活动，观察借出、归还、缩容和替换。";
            foreach (var field in new[] { "slots", "active", "free", "created", "hits", "history", "scale" })
                root.Q<Label>(field).text = "—";
            m_samples.Clear();
            m_rows.Clear();
            m_events.Clear();
            RefreshTables();
            m_chart.MarkDirtyRepaint();
            return;
        }

        var manager = m_frame.Pools;
        m_now = manager.Now;
        manager.ReadSnapshots(m_rows, m_events);
        m_rows.Sort((a,b) => string.CompareOrdinal(a.Key, b.Key));
        int active = 0, free = 0;
        foreach (var row in m_rows) { active += row.Active; free += row.Free; }
        m_status.text = m_frame.gameObject.scene.name + "   /   " + m_frame.name;
        root.Q<Button>("freeze").SetEnabled(true);
        root.Q<Label>("slots").text = $"{manager.ResidentCount} / {manager.MaxPools}";
        root.Q<Label>("active").text = active.ToString();
        root.Q<Label>("free").text = free.ToString();
        root.Q<Label>("created").text = manager.TotalCreated.ToString();
        root.Q<Label>("hits").text = manager.TotalReused.ToString();
        root.Q<Label>("history").text = (manager.RecordCount - manager.ResidentCount).ToString();
        m_samples.Enqueue((m_now, active, free));
        while (m_samples.Count > 256 || m_samples.Peek().t < m_now - 60) m_samples.Dequeue();
        m_max = 5;
        foreach (var p in m_samples) m_max = Math.Max(m_max, Math.Max(p.active, p.free));
        root.Q<Label>("scale").text = m_max.ToString();
        m_chart.MarkDirtyRepaint();
        if (!m_configuring) RefreshTables();
    }

    void PaintChart(MeshGenerationContext context)
    {
        var pen = context.painter2D;
        float w = m_chart.contentRect.width, h = m_chart.contentRect.height - 4;
        if (w < 1 || h < 1) return;
        pen.lineWidth = 1;
        pen.strokeColor = new Color32(57, 74, 95, 255);
        pen.BeginPath();
        for (int i = 0; i <= 4; i++)
        {
            float y = 2 + h * i / 4;
            pen.MoveTo(new Vector2(0, y));
            pen.LineTo(new Vector2(w, y));
        }
        pen.Stroke();
        for (int line = 0; line < 2; line++)
        {
            pen.strokeColor = line == 0 ? new Color32(135,182,255,255) : new Color32(86,221,197,255);
            pen.lineWidth = 2;
            pen.BeginPath();
            bool first = true;
            float previous = 0;
            foreach (var p in m_samples)
            {
                float x = w * (1 - (float)(m_now - p.t) / 60);
                float y = 2 + h * (1 - (line == 0 ? p.free : p.active) / (float)m_max);
                if (first) pen.MoveTo(new Vector2(x, y));
                else { pen.LineTo(new Vector2(x, previous)); pen.LineTo(new Vector2(x, y)); }
                first = false;
                previous = y;
            }
            if (!first) pen.Stroke();
        }
    }

    static Label Text(VisualElement parent, string text, params string[] classes)
    {
        var label = new Label(text);
        foreach (var name in classes) label.AddToClassList(name);
        parent.Add(label);
        return label;
    }

    static VisualElement Line(VisualElement parent, string className)
    {
        var line = new VisualElement();
        line.AddToClassList("line");
        line.AddToClassList(className);
        parent.Add(line);
        return line;
    }

    string Next(Snapshot row)
    {
        if (row.Active > 0) return "使用中";
        if (row.IdleSince < 0) return "预留中";
        double end = row.IdleSince + row.Policy.idleTTL;
        if (row.NextTrim >= 0 && (row.State == UIPoolState.Pinned || row.NextTrim < end))
            return $"减半 {Math.Ceiling(Math.Max(0, row.NextTrim - m_now))}s";
        return row.State == UIPoolState.Pinned ? "长期保留" : $"到期 {Math.Ceiling(Math.Max(0, end - m_now))}s";
    }

    void RefreshTables()
    {
        int index = 0;
        foreach (var row in m_rows)
        {
            if (!Matches(row.Key, m_filter)) continue;
            if (m_table.childCount == index)
            {
                var line = Line(m_table, "table-row");
                var left = new VisualElement();
                left.AddToClassList("col-key");
                line.Add(left);
                Text(left, "", "cut");
                Text(left, "", "tiny", "sub", "cut");
                Text(line, "", "col-state");
                InstanceButton(line, true);
                InstanceButton(line, false);
                for (int i = 0; i < 5; i++) Text(line, "", "col-number");
                Text(line, "", "col-next");
                var actions = Line(line, "col-actions");
                ActionButton(actions, "预览", () => GoToPrefab((string)line.userData, true));
                ActionButton(actions, "配置", () => EditKey((string)line.userData));
            }
            var visual = m_table[index++];
            visual.userData = row.Key;
            ((Label)visual[0][0]).text = Title(row.Key);
            ((Label)visual[0][1]).text = row.Key;
            ((Label)visual[1]).text = State(row);
            visual[1].EnableInClassList("gold", row.State == UIPoolState.Hot);
            visual[1].EnableInClassList("key", row.State == UIPoolState.Pinned);
            ((Button)visual[2]).text = row.Active.ToString();
            ((Button)visual[3]).text = row.Free.ToString();
            visual[2].SetEnabled(row.Active > 0);
            visual[3].SetEnabled(row.Free > 0);
            ((Label)visual[4]).text = row.Limit.ToString();
            ((Label)visual[5]).text = row.Peak.ToString();
            ((Label)visual[6]).text = row.Rounds.ToString();
            ((Label)visual[7]).text = row.Created.ToString();
            ((Label)visual[8]).text = row.Reused.ToString();
            ((Label)visual[9]).text = Next(row);
            visual.tooltip = $"{row.Key}   ·   最后归还序号 {row.LastReturn}   ·   {row.Samples} 段空闲样本   ·   减半周期 {row.Period:0.##} 秒";
        }
        while (m_table.childCount > index) m_table.RemoveAt(m_table.childCount - 1);
        if (m_rows.Count > 0)
            m_hint.text = index == 0 ? "没有匹配的记录" : "点击借出或空闲数量可定位实例。悬停可查看归还序号、空闲样本和周期。";
        else if (m_frame) m_hint.text = "暂无记录。打开已配置的列表或控件开始采样。";
        index = 0;
        for (int i = m_events.Count - 1; i >= 0; --i)
        {
            var e = m_events[i];
            var row = e.Status;
            if (!Matches(row.Key, m_filter)) continue;
            if (index == m_log.childCount) Text(m_log, "", "event", "sub");
            var label = (Label)m_log[index++];
            label.text = $"{e.Time,6:0.0}s      {e.Action}      {Title(row.Key)}      {State(row)}      借出 {row.Active}   /   空闲 {row.Free}";
            label.EnableInClassList("gold", e.Action == "被替换" || e.Action == "名额已满");
            label.EnableInClassList("teal", e.Action == "缩容" || e.Action == "到期");
        }
        while (m_log.childCount > index) m_log.RemoveAt(m_log.childCount - 1);
    }
}
