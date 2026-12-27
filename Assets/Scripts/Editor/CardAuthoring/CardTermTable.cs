using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace AChen.CardAuthoring
{
    /// <summary>仅供卡牌管理器显示。组内的英文键与配置原文相同，译名不进入卡牌数据。</summary>
    public sealed class CardTermTable : ScriptableObject
    {
        public const string Path = "Assets/Scripts/Editor/CardAuthoring/CardTermTable.asset";

        [Serializable]
        sealed class Term
        {
            public string English = "";
            public string Chinese = "";
        }

        [Serializable]
        sealed class Group
        {
            public string Key = "";
            public string Title = "";
            public Term[] Terms = Array.Empty<Term>();
        }

        [SerializeField] Group[] m_Groups = Array.Empty<Group>();
        readonly Dictionary<(string, string), string> m_words = new();
        readonly Dictionary<(string, string), string> m_labels = new();
        static readonly Regex Parts = new(@"[A-Za-z_][A-Za-z0-9_]*|>=|<=|[=;|:]", RegexOptions.CultureInvariant);

        public static CardTermTable Load() => AssetDatabase.LoadAssetAtPath<CardTermTable>(Path);

        [MenuItem("Tools/卡牌/中英文映射表", priority = 12)]
        public static void Locate()
        {
            var table = Load();
            Selection.activeObject = table;
            EditorGUIUtility.PingObject(table);
        }

        void OnEnable() => Index();
        void OnValidate() => Index();

        void Index()
        {
            m_words.Clear();
            m_labels.Clear();
            foreach (var group in m_Groups)
            foreach (var term in group.Terms)
                m_words[(group.Key, term.English)] = term.Chinese;
        }

        public string[] Labels(string section, string[] codes) =>
            Array.ConvertAll(codes, code => Label(section, code));

        public string Label(string section, string code)
        {
            if (code.Length == 0) return code;
            var key = (section, code);
            if (m_labels.TryGetValue(key, out var label)) return label;
            if (m_words.TryGetValue(key, out var meaning) && meaning.Length > 0)
                return m_labels[key] = code + "（" + meaning + "）";
            // 自由输入的表达式按词拆解。保留原始数字、前导零和输入中的未完成词条。
            if (section is "Filter" or "ValueFrom" or "ChainCategory" or "ChainFilter")
            {
                string description = Parts.Replace(code, part =>
                {
                    string term = part.Value;
                    if (m_words.TryGetValue((section, term), out string value)) return value;
                    if (section == "ValueFrom" && m_words.TryGetValue(("Subject", term), out value)) return value;
                    return m_words.TryGetValue(("Filter", term), out value) ? value : term;
                });
                if (description != code) return code + "（" + description + "）";
            }
            return code;
        }

        public static string FilterSection(string op) => op switch
        {
            "ChainAny" => "ChainCategory",
            "ChainResponse" => "ChainFilter",
            "SelfSummonMethod" or "SummonedBy" or "OnlySummonMethod" => "Method",
            "SkipPhase" => "Phase",
            _ => "Filter"
        };
    }
}
