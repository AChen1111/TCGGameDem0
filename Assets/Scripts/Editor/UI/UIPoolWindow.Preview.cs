using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

public sealed partial class UIPoolWindow
{
    void EditKey(string key)
    {
        m_selected = key;
        m_ruleSearch.SetValueWithoutNotify("");
        BuildChoices();
        BuildEdit();
        ShowConfig(true);
        m_choices.ScrollTo(m_choices.Children().Single(item => (string)item.userData == key));
    }

    // 仅在点击时解析资源。池配置只保存键，避免把全部预制体变成配置资产的依赖。
    public static string PrefabPath(string key)
    {
        string name = key == "DragCard" ? nameof(DeckEditWindow) : key;
        var paths = AssetDatabase.FindAssets(name + " t:Prefab", new[] { "Assets/UI/Prefab" })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(path => Path.GetFileNameWithoutExtension(path) == name)
            .ToArray();
        if (paths.Length != 1)
            throw new InvalidOperationException($"{name} 在 Assets/UI/Prefab 下匹配到 {paths.Length} 个预制体，请使用唯一名称。");
        return paths[0];
    }

    void GoToPrefab(string key, bool preview)
    {
        string path;
        try { path = PrefabPath(key); }
        catch (InvalidOperationException e) { ShowNotification(new GUIContent(e.Message)); return; }
        if (!preview)
        {
            EditorUtility.FocusProjectWindow();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
            return;
        }

        var stage = PrefabStageUtility.OpenPrefab(path);
        // 用户可以在 Unity 的未保存提示中取消切换。
        if (stage == null) return;
        GameObject target = stage.prefabContentsRoot;
        if (key == "DragCard")
        {
            var components = new SerializedObject(target).FindProperty("m_Component");
            var window = Enumerable.Range(0, components.arraySize)
                .Select(i => components.GetArrayElementAtIndex(i).FindPropertyRelative("component").objectReferenceValue)
                .OfType<DeckEditWindow>().Single();
            var card = new SerializedObject(window).FindProperty("m_DragCard").objectReferenceValue;
            target = ((DeckCardView)card).gameObject;
        }
        Selection.activeGameObject = target;
        EditorGUIUtility.PingObject(target);
        SceneView.lastActiveSceneView?.FrameSelected();
    }

    void InstanceButton(VisualElement line, bool borrowed)
    {
        var button = ActionButton(line, "", () => SelectInstances((string)line.userData, borrowed));
        button.AddToClassList("instance");
        button.AddToClassList("col-number");
        button.AddToClassList(borrowed ? "teal" : "key");
        button.tooltip = borrowed ? "在层级中选中当前借出的实例" : "在层级中选中当前空闲的实例";
    }

    void SelectInstances(string key, bool borrowed)
    {
        var ids = new List<EntityId>();
        if (m_frame) m_frame.Pools.CopyInstanceIds(key, borrowed, ids);
        var objects = ids.Select(EditorUtility.EntityIdToObject).Where(item => item).ToArray();
        if (objects.Length == 0)
        {
            ShowNotification(new GUIContent("这些实例已归还、释放或切换了场景。"));
            return;
        }
        Selection.objects = objects;
        EditorGUIUtility.PingObject(objects[0]);
    }
}
