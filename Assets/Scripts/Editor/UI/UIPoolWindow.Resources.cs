using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using ResourceSnapshot = AddressableLoader.ResourceSnapshot;

public sealed partial class UIPoolWindow
{
    [SerializeField] bool m_showResources;
    readonly List<ResourceSnapshot> m_resources = new();
    readonly Dictionary<Object, long> m_sizes = new();
    ScrollView m_resourceTable;
    TextField m_resourceSearch;
    double m_nextResourceSample;

    void CreateResourceUI()
    {
        m_resourceTable = rootVisualElement.Q<ScrollView>("resourceRows");
        m_resourceSearch = rootVisualElement.Q<TextField>("resourceSearch");
        m_resourceSearch.SetValueWithoutNotify("");
        m_resourceSearch.textEdition.placeholder = "名称、类型、持有者";
        m_resourceSearch.RegisterValueChangedCallback(_ => SampleResources());
        rootVisualElement.Q<Button>("resourcesTab").clicked += () => ShowConfig(false, true);
    }

    void ClearResourceTable()
    {
        m_sizes.Clear();
        m_resources.Clear();
        m_resourceTable.Clear();
    }

    void SampleResources()
    {
        m_nextResourceSample = EditorApplication.timeSinceStartup + .5;
        bool playing = EditorApplication.isPlaying && AddressableLoader.HasInstance;
        m_status.text = playing ? "资源采样中" : "等待运行";
        m_resources.Clear();
        m_sizes.Clear();
        if (playing) AddressableLoader.Instance.ReadResources(m_resources);
        m_resources.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        string filter = m_resourceSearch.value.Trim();
        int index = 0;
        foreach (var row in m_resources)
        {
            long size = 0;
            foreach (var obj in row.Objects)
            {
                if (!m_sizes.TryGetValue(obj, out var bytes))
                    m_sizes.Add(obj, bytes = Profiler.GetRuntimeMemorySizeLong(obj));
                size += bytes;
            }
            if (!Matches(row.Name, filter) && !Matches(row.Kind, filter) &&
                !Matches(row.Owners, filter) && !Matches(row.Paths, filter)) continue;
            if (m_resourceTable.childCount == index) AddResourceRow();
            var line = m_resourceTable[index++];
            line.userData = row;
            ((Label)line[0][0]).text = row.Name;
            ((Label)line[0][1]).text = row.Cards > 0 ? $"{row.Kind}   ·   {row.Cards} 张卡图" : row.Kind;
            ((Label)line[1]).text = row.References.ToString();
            ((Label)line[2]).text = row.References == 0 ? "—" : row.Owners;
            ((Label)line[3]).text = row.Objects.Length == 0 ? "—" : EditorUtility.FormatBytes(size);
            ((Label)line[4]).text = !row.Ready ? "加载中" : row.Resident ? "常驻" :
                row.References == 0 ? $"{Math.Ceiling(row.Remaining)}s 后释放" : "使用中";
            line[4].EnableInClassList("gold", row.Releasable);
            line[4].EnableInClassList("teal", row.Ready && !row.Releasable);
            line[5][1].SetEnabled(row.Releasable);
            line.tooltip = $"{row.Name}   ·   {row.Kind}\n{row.Owners}\n{row.Paths}".TrimEnd();
        }
        while (m_resourceTable.childCount > index) m_resourceTable.RemoveAt(m_resourceTable.childCount - 1);
        var root = rootVisualElement;
        root.Q<Label>("resourceCount").text = m_resources.Count.ToString();
        root.Q<Label>("resourceRefs").text = m_resources.Sum(row => row.References).ToString();
        root.Q<Label>("cachedCards").text = m_resources.Sum(row => row.Cards).ToString();
        root.Q<Label>("idleResources").text = m_resources.Count(row => row.Releasable).ToString();
        root.Q<Label>("resourceBytes").text = EditorUtility.FormatBytes(m_sizes.Values.Sum());
        root.Q<Label>("resourceHint").text = !playing ? "进入运行模式并加载界面后，在这里查看资源使用情况。" :
            index == 0 ? "暂无匹配的资源" : $"显示 {index} 项。仅可手动释放已加载且引用数为零的资源。";
    }

    void AddResourceRow()
    {
        var line = Line(m_resourceTable, "resource-row");
        var key = new VisualElement();
        key.AddToClassList("col-resource");
        line.Add(key);
        Text(key, "", "cut");
        Text(key, "", "tiny", "sub", "cut");
        Text(line, "", "col-number");
        Text(line, "", "col-owner", "cut");
        Text(line, "", "col-memory");
        Text(line, "", "col-release");
        var actions = Line(line, "col-actions");
        ActionButton(actions, "定位", () =>
        {
            var row = (ResourceSnapshot)line.userData;
            string path = AssetDatabase.GUIDToAssetPath(row.Guid);
            EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(path));
        });
        ActionButton(actions, "释放", () =>
        {
            if (!AddressableLoader.HasInstance || !AddressableLoader.Instance.ReleaseIdle((ResourceSnapshot)line.userData))
                ShowNotification(new GUIContent("资源状态已变化，请查看最新引用。"));
            SampleResources();
        });
    }
}
