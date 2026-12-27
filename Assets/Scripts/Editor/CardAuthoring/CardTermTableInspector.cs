using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AChen.CardAuthoring
{
    [CustomEditor(typeof(CardTermTable))]
    public sealed class CardTermTableInspector : Editor
    {
        string m_query = "";
        int m_group;
        string m_newKey = "", m_newName = "";

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var groups = serializedObject.FindProperty("m_Groups");
            string Title(int i) => groups.GetArrayElementAtIndex(i).FindPropertyRelative("Title").stringValue;
            var titles = new string[groups.arraySize];
            for (int i = 0; i < titles.Length; i++) titles[i] = Title(i);
            EditorGUILayout.HelpBox("按用途维护中文名称。英文来自配置，修改中文只影响卡牌管理器。输入关键词可跨分组查找。", MessageType.Info);
            m_query = EditorGUILayout.TextField("搜索中英文", m_query);
            bool searching = m_query.Length > 0;
            using (new EditorGUI.DisabledScope(searching))
                m_group = EditorGUILayout.Popup("分组", m_group, titles);
            for (int i = 0; i < groups.arraySize; i++)
            {
                if (!searching && i != m_group) continue;
                var terms = groups.GetArrayElementAtIndex(i).FindPropertyRelative("Terms");
                var keys = new HashSet<string>(StringComparer.Ordinal);
                bool header = false;
                for (int j = 0; j < terms.arraySize; j++)
                {
                    var row = terms.GetArrayElementAtIndex(j);
                    string key = row.FindPropertyRelative("English").stringValue;
                    var chinese = row.FindPropertyRelative("Chinese");
                    keys.Add(key);
                    if (searching && key.IndexOf(m_query, StringComparison.OrdinalIgnoreCase) < 0
                        && !chinese.stringValue.Contains(m_query)) continue;
                    if (!header)
                    {
                        EditorGUILayout.Space();
                        EditorGUILayout.LabelField(titles[i], EditorStyles.boldLabel);
                        header = true;
                    }
                    using var line = new EditorGUILayout.HorizontalScope();
                    EditorGUILayout.LabelField(new GUIContent(key, key), EditorStyles.wordWrappedMiniLabel,
                        GUILayout.Width(EditorGUIUtility.currentViewWidth * .4f));
                    EditorGUILayout.PropertyField(chinese, GUIContent.none);
                }
                if (searching) continue;
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("新增映射", EditorStyles.boldLabel);
                m_newKey = EditorGUILayout.TextField("英文原文", m_newKey);
                m_newName = EditorGUILayout.TextField("中文名称", m_newName);
                bool duplicate = keys.Contains(m_newKey.Trim());
                using var disabled = new EditorGUI.DisabledScope(duplicate ||
                    string.IsNullOrWhiteSpace(m_newKey) || string.IsNullOrWhiteSpace(m_newName));
                if (GUILayout.Button(duplicate ? "分组中已有此英文" : "添加到当前分组"))
                {
                    int index = terms.arraySize++;
                    var term = terms.GetArrayElementAtIndex(index);
                    term.FindPropertyRelative("English").stringValue = m_newKey.Trim();
                    term.FindPropertyRelative("Chinese").stringValue = m_newName.Trim();
                    m_newKey = m_newName = "";
                    GUI.FocusControl("");
                }
            }
            if (serializedObject.ApplyModifiedProperties())
                foreach (var window in Resources.FindObjectsOfTypeAll<CardAuthoringWindow>()) window.Repaint();
        }
    }
}
