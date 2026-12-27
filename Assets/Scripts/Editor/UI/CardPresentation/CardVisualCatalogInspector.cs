using System;
using UnityEditor;
using UnityEngine;

/// <summary>显示预设按场景分组。固定索引与场景标识由安装器维护，不允许通过拖动破坏编号。</summary>
[CustomEditor(typeof(CardVisualCatalog))]
public sealed class CardVisualCatalogInspector : Editor
{
    static readonly string[] Names = { "商城预览", "抽卡结果", "组牌候选", "已组卡牌", "合成列表", "分解列表",
        "工坊详情", "邮件与活动奖励", "卡牌详情", "卡图放大", "对战与回放" };

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        var profiles = serializedObject.FindProperty("m_Profiles");
        EditorGUILayout.LabelField("场景预设", EditorStyles.boldLabel);
        for (int i = 0; i < profiles.arraySize; i++)
        {
            var row = profiles.GetArrayElementAtIndex(i);
            var context = (CardDisplayContext)row.FindPropertyRelative("Context").intValue;
            row.isExpanded = EditorGUILayout.Foldout(row.isExpanded, Names[(int)context], true);
            if (!row.isExpanded) continue;
            using var indent = new EditorGUI.IndentLevelScope();
            void Field(string key, string title) =>
                EditorGUILayout.PropertyField(row.FindPropertyRelative(key), new GUIContent(title));

            Field("Quality", "卡图清晰度");
            bool deck = context is CardDisplayContext.DeckCandidate or CardDisplayContext.DeckEntry;
            bool workshop = context is CardDisplayContext.Craft or CardDisplayContext.Dismantle;
            if (deck || workshop || context is CardDisplayContext.WorkshopDetail or CardDisplayContext.Reward)
                Field("Count", "数量来源");
            if (deck || workshop || context is CardDisplayContext.WorkshopDetail or CardDisplayContext.Detail or CardDisplayContext.ShopPreview)
                Field("ShowLimit", "显示禁限");
            if (deck || workshop || context is CardDisplayContext.WorkshopDetail or CardDisplayContext.Detail)
                Field("ShowName", "显示卡名");
            if (deck) Field("ShowVersion", "无卡名时显示材质名称");
            if (deck || workshop || context == CardDisplayContext.Battle) Field("ShowSelection", "选中描边");
            if (deck || workshop) Field("DimUnavailable", "未持有时置灰");
            if (context is CardDisplayContext.Detail or CardDisplayContext.Battle) Field("ShowStats", "显示攻守");
            if (context is CardDisplayContext.Detail or CardDisplayContext.Reward or CardDisplayContext.WorkshopDetail
                or CardDisplayContext.ShopPreview or CardDisplayContext.Battle) Field("AllowInspect", "允许查看");
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("公共资源", EditorStyles.boldLabel);
        Resources("m_Materials", "材质", Enum.GetNames(typeof(CardShaderType)));
        Resources("m_Limits", "禁限图标", new[] { "禁止", "限制", "准限制" });
        Resources("m_Attributes", "属性图标", Enum.GetNames(typeof(CardAttribute)), 1);
        Resources("m_FrameColors", "卡框颜色", Enum.GetNames(typeof(CardFrame)));
        serializedObject.ApplyModifiedProperties();
    }

    void Resources(string key, string label, string[] names, int offset = 0)
    {
        var array = serializedObject.FindProperty(key);
        array.isExpanded = EditorGUILayout.Foldout(array.isExpanded, label, true);
        if (!array.isExpanded) return;
        using var indent = new EditorGUI.IndentLevelScope();
        for (int i = 0; i < array.arraySize; i++)
            EditorGUILayout.PropertyField(array.GetArrayElementAtIndex(i), new GUIContent(names[i + offset]));
    }
}
