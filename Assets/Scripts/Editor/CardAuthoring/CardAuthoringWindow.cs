using System;
using System.IO;
using System.Linq;
using AChen.Duel.Core;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

namespace AChen.CardAuthoring
{
    /// <summary>只编辑卡牌的源数据。导出和现有 Tools/AddToBytes 共用入口。</summary>
    public sealed partial class CardAuthoringWindow : EditorWindow
    {
        static readonly string[] Pages = { "属性", "效果编排", "召唤策略与素材", "原画与动画", "构筑与卡池", "多语言" };
        static readonly string[] Limits = { "禁止 · 0", "限制 · 1", "准限制 · 2", "不限 · 3" };
        static readonly string[] TextLabels = { "卡名", "类型行", "卡文" };
        static readonly string[] MonsterFrames = Enum.GetNames(typeof(CardFrame)).Except(new[] { "None", "Spell", "Trap" }).ToArray();
        static readonly string[] MaterialNames = { "普通", "炫彩", "镜碎", "描边", "金沙" };

        [SerializeField] string m_selected = "", m_search = "", m_newId = "";
        [SerializeField] int m_page;
        [SerializeField] string m_snapshot = "", m_saved = "";
        [SerializeField] bool m_english;
        [SerializeField] CardDisplayContext m_context = CardDisplayContext.Detail;
        CardVisualCatalog m_visuals;
        CardTermTable m_terms;
        CardSourceStore m_store;
        CardDraft m_draft;
        Vector2 m_listScroll, m_editScroll, m_previewScroll;
        int m_art, m_rarity;
        string m_status = "选择一张卡编辑。保存修改源文件，导出生成运行时配置。";
        bool m_error;

        [MenuItem("Tools/卡牌/卡牌管理器", priority = 10)]
        [MenuItem("Window/TCG/卡牌管理器")]
        public static void Open()
        {
            var window = GetWindow<CardAuthoringWindow>("卡牌管理器");
            window.minSize = new Vector2(1060, 620);
            window.Show();
        }

        [MenuItem("Tools/卡牌/校验全部卡牌源数据", priority = 11)]
        public static void ValidateSources()
        {
            var store = new CardSourceStore();
            foreach (string id in store.Ids)
            {
                try { store.Validate(store.Read(id)); }
                catch (Exception ex) { throw new InvalidDataException(id + "  " + ex.Message, ex); }
            }
            ALog.Log("卡牌源数据已校验。", ALogCategories.Default);
        }

        void OnEnable()
        {
            saveChangesMessage = "卡牌管理器存在尚未保存的源数据。";
            Execute(() =>
            {
                LoadStore();
                if (m_snapshot.Length == 0) Select(m_selected);
                else
                {
                    m_draft = JsonConvert.DeserializeObject<CardDraft>(m_snapshot);
                    hasUnsavedChanges = m_saved != m_snapshot;
                }
            });
        }

        void LoadStore()
        {
            m_terms = CardTermTable.Load();
            m_store = new CardSourceStore();
            if (m_selected.Length == 0) m_selected = m_store.Ids.First();
            CardDraft.Require(File.Exists(CardPresentationInstaller.CatalogPath), "请先使用 Tools/卡牌/同步展示资源引用，再重新载入。");
            m_visuals = AssetDatabase.LoadAssetAtPath<CardVisualCatalog>(CardPresentationInstaller.CatalogPath);
        }

        void Select(string id)
        {
            var draft = m_store.Read(id);
            m_selected = id;
            SetDraft(draft, false);
        }

        void SetDraft(CardDraft draft, bool creating)
        {
            m_draft = draft;
            m_saved = creating ? "" : JsonConvert.SerializeObject(m_draft);
            m_editScroll = m_previewScroll = Vector2.zero;
            m_art = m_rarity = 0;
            m_folds.Clear();
            MarkChanges();
        }

        void MarkChanges()
        {
            m_snapshot = JsonConvert.SerializeObject(m_draft);
            hasUnsavedChanges = m_snapshot != m_saved;
        }

        bool Abandon() => !hasUnsavedChanges || EditorUtility.DisplayDialog("放弃当前修改？",
            "卡号 " + m_draft.Id + " 的未保存编辑将被丢弃。", "放弃修改", "继续编辑");

        void SaveSource()
        {
            new CardSourceStore().Save(m_draft, m_saved);
            LoadStore();
            Select(m_draft.Id);
            m_status = "已保存 " + m_selected + " 的源数据。完成编辑后可统一导出。";
        }

        public override void SaveChanges()
        {
            SaveSource();
            base.SaveChanges();
        }

        public override void DiscardChanges()
        {
            m_snapshot = "";
            base.DiscardChanges();
        }

        void Execute(Action action)
        {
            try { m_error = false; action(); }
            catch (Exception error) when (error is not ExitGUIException)
            {
                m_status = error.Message;
                m_error = true;
            }
        }

        void Navigation(Action action)
        {
            GUI.FocusControl("");
            Execute(action);
            Repaint();
            GUIUtility.ExitGUI();
        }

        void Edited()
        {
            MarkChanges();
            GUI.FocusControl("");
            Repaint();
            GUIUtility.ExitGUI();
        }

        void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("  TCG   /   卡牌管理器", EditorStyles.boldLabel, GUILayout.Width(168));
                if (GUILayout.Button("重新载入", EditorStyles.toolbarButton))
                    Navigation(() =>
                    {
                        if (!Abandon()) return;
                        LoadStore(); Select(m_selected); m_status = "已重新载入磁盘上的卡牌源文件。";
                    });
                if (GUILayout.Button("中英文映射表", EditorStyles.toolbarButton)) CardTermTable.Locate();
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(m_draft is null))
                {
                    if (GUILayout.Button("校验当前卡", EditorStyles.toolbarButton))
                        Navigation(() =>
                        {
                            new CardSourceStore().Validate(m_draft);
                            m_status = "已校验当前卡。跨卡引用和完整素材配方在导出时校验。";
                        });
                    if (GUILayout.Button(hasUnsavedChanges ? "保存修改 *" : "保存", EditorStyles.toolbarButton))
                        Navigation(SaveSource);
                    using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                        if (GUILayout.Button("保存并导出全部", EditorStyles.toolbarButton))
                            Navigation(() =>
                            {
                                if (hasUnsavedChanges) SaveSource();
                                PublishedConfigBuilder.Prepare();
                                UiAtlasPrebuild.SyncCardArtIfChanged();
                                CardCutinCatalog.Apply();
                                m_status = "已生成本地卡库、运行时配置及召唤演出引用。";
                            });
                }
                if (GUILayout.Button("决斗调试", EditorStyles.toolbarButton)) AChen.Duel.Editor.DuelDebugWindow.Open();
            }
            if (m_draft is not null)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    Library();
                    using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true)))
                    {
                        GUILayout.Space(8);
                        EditorGUILayout.LabelField(m_draft.text[0][1] + "    " + m_draft.Id, EditorStyles.boldLabel);
                        int page = GUILayout.Toolbar(m_page, Pages, GUILayout.Height(26));
                        if (page != m_page) { m_page = page; m_editScroll = Vector2.zero; GUI.FocusControl(""); }
                        using var scroll = new EditorGUILayout.ScrollViewScope(m_editScroll);
                        m_editScroll = scroll.scrollPosition;
                        using var labels = new LabelSize(122);
                        EditorGUI.BeginChangeCheck();
                        switch (m_page)
                        {
                            case 0: Basic(); break;
                            case 1: Effects(); break;
                            case 2: Summon(); break;
                            case 3: Artwork(); break;
                            case 4: Deck(); break;
                            case 5: Localization(); break;
                        }
                        if (EditorGUI.EndChangeCheck()) MarkChanges();
                    }
                    Preview();
                }
            }
            EditorGUILayout.HelpBox(m_status, m_error ? MessageType.Error : MessageType.None);
        }

        readonly struct LabelSize : IDisposable
        {
            readonly float m_previous;
            public LabelSize(float width) { m_previous = EditorGUIUtility.labelWidth; EditorGUIUtility.labelWidth = width; }
            public void Dispose() => EditorGUIUtility.labelWidth = m_previous;
        }

        void Library()
        {
            using var left = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(232));
            GUILayout.Space(5);
            EditorGUILayout.LabelField("卡牌目录    " + m_store.Ids.Length, EditorStyles.boldLabel);
            m_search = EditorGUILayout.TextField(m_search, EditorStyles.toolbarSearchField);
            using (var scroll = new EditorGUILayout.ScrollViewScope(m_listScroll))
            {
                m_listScroll = scroll.scrollPosition;
                foreach (string id in m_store.Ids)
                {
                    var text = m_store.Names[id];
                    if (m_search.Length > 0 && !text.Any(s => s.IndexOf(m_search.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    var label = new GUIContent(id + "   " + text[1], text[1] + "\n" + text[2]);
                    if (GUILayout.Toggle(m_draft.Id == id, label, EditorStyles.toolbarButton, GUILayout.Height(23)) && m_draft.Id != id)
                        Navigation(() =>
                        {
                            if (!Abandon()) return;
                            Select(id);
                            m_status = CardSourceStore.Cards + id + ".json";
                        });
                }
            }
            GUILayout.Space(4);
            EditorGUILayout.LabelField("新卡号（8 位）", EditorStyles.miniBoldLabel);
            m_newId = EditorGUILayout.TextField(m_newId);
            using (new EditorGUI.DisabledScope(!CardDraft.ValidId(m_newId)))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("新建卡牌")) NewCard("");
                if (GUILayout.Button(new GUIContent("复制已保存卡", "复制基础数据、文本、原子效果、召唤策略、专属召唤手续和素材配方，不复制异画、动画、卡池和禁限。")))
                    NewCard(m_selected);
            }
        }

        void NewCard(string from) => Navigation(() =>
        {
            if (!Abandon()) return;
            SetDraft(m_store.Create(m_newId, from), true);
            m_page = 0; m_newId = "";
            m_status = "新卡需准备对应的中英文 JPG。复制时复用基础属性、文案、原子效果、召唤策略、手续与配方，请核对所有引用。";
        });

        static void Header(string title)
        {
            GUILayout.Space(9);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        string Choice(string label, string current, string[] options, string group)
        {
            int index = Array.IndexOf(options, current);
            int next = EditorGUILayout.Popup(label, index, m_terms.Labels(group, options));
            return next == index ? current : options[next];
        }

        void Basic()
        {
            var c = m_draft.card;
            Header("身份与规则");
            m_draft.text[0][1] = EditorGUILayout.TextField("中文卡名", m_draft.text[0][1]);
            m_draft.text[0][2] = EditorGUILayout.TextField("英文卡名", m_draft.text[0][2]);
            c.japaneseName = EditorGUILayout.TextField("日文卡名", c.japaneseName);
            c.originalNameId = EditorGUILayout.TextField("原名编号", c.originalNameId);
            string kind = Choice("类型", c.kind, new[] { "Monster", "Spell", "Trap" }, "CardKind");
            if (kind != c.kind)
            {
                c.kind = kind;
                bool monster = kind == "Monster";
                c.frame = monster ? "Normal" : kind;
                c.canNormalSummon = monster;
                c.spellTrapType = monster ? "None" : "Normal";
                c.attribute = monster ? "Light" : "None"; c.race = monster ? "Warrior" : "None";
                c.attack = c.defense = c.linkArrows = 0; c.level = monster ? 1 : 0;
                c.flags = Array.Empty<string>(); c.materialLine = false;
            }
            if (c.kind == "Monster")
            {
                Header("怪兽属性");
                string frame = Choice("卡框", c.frame, MonsterFrames, "CardFrame");
                if (frame != c.frame)
                {
                    c.frame = frame;
                    c.canNormalSummon = frame is "Normal" or "Effect";
                    c.materialLine = c.Extra;
                    if (frame == "Effect") c.flags = c.flags.Union(new[] { "Effect" }).ToArray();
                    if (frame == "Normal") c.flags = c.flags.Except(new[] { "Effect" }).ToArray();
                    if (frame == "Link") c.defense = 0;
                    else c.linkArrows = 0;
                }
                c.level = EditorGUILayout.IntField(frame == "Xyz" ? "阶级" : frame == "Link" ? "LINK" : "等级", c.level);
                c.attribute = Choice("属性", c.attribute, Attributes, "CardAttribute");
                c.race = Choice("种族", c.race, Races, "CardRace");
                c.attack = EditorGUILayout.IntField("攻击力", c.attack);
                if (frame == "Link") c.linkArrows = EditorGUILayout.IntField("连接箭头掩码", c.linkArrows);
                else c.defense = EditorGUILayout.IntField("防御力", c.defense);
                c.flags = SelectNames("特性", c.flags, Enum.GetNames(typeof(CardFlags)).Skip(1).ToArray(), "CardFlags");
                c.canNormalSummon = EditorGUILayout.Toggle("允许通常召唤", c.canNormalSummon);
                if (c.Extra) c.materialLine = EditorGUILayout.Toggle("卡文首行为素材", c.materialLine);
            }
            else c.spellTrapType = Choice("魔陷类型", c.spellTrapType, Enum.GetNames(typeof(CardSpellTrapType)).Skip(1).ToArray(), "CardSpellTrapType");
            Header("系列编号");
            for (int i = 0; i < c.setCodes.Length; i++)
            {
                using var line = new EditorGUILayout.HorizontalScope();
                c.setCodes[i] = EditorGUILayout.IntField(c.setCodes[i]);
                GUILayout.Label("0x" + c.setCodes[i].ToString("X"), GUILayout.Width(76));
                if (GUILayout.Button("移除", GUILayout.Width(54))) { ArrayUtility.RemoveAt(ref c.setCodes, i); Edited(); }
            }
            if (GUILayout.Button("＋ 添加系列")) { ArrayUtility.Add(ref c.setCodes, 1); Edited(); }
            Header("来源");
            c.officialSourceUrl = EditorGUILayout.TextField("参考链接", c.officialSourceUrl);
            c.reviewStatus = EditorGUILayout.TextField("校对说明", c.reviewStatus);
        }

        void Localization()
        {
            Header("Translations.csv");
            EditorGUILayout.HelpBox("效果编号与能力 ID 一一对应。卡文按 ①：②： 分段，删除一条时保留其他编号。卡图内的印刷文字需单独更新。", MessageType.Info);
            for (int i = 0; i < m_draft.text.Length; i++)
            {
                var row = m_draft.text[i];
                Header(TextLabels[i] + "    " + row[0]);
                for (int j = 1; j <= 2; j++)
                {
                    EditorGUILayout.LabelField(j == 1 ? "中文" : "English", EditorStyles.miniLabel);
                    row[j] = EditorGUILayout.TextArea(row[j], EditorStyles.textArea, GUILayout.MinHeight(i == 2 ? 115 : 26));
                }
            }
        }

        void Deck()
        {
            Header("构筑");
            EditorGUILayout.LabelField("所属分区", m_draft.card.Extra ? "额外卡组" : "主卡组");
            m_draft.limit = EditorGUILayout.Popup("同名上限", m_draft.limit, Limits);
            EditorGUILayout.HelpBox("禁限按规则同名卡合计。持有数量按基础卡号和材质合计，原画与异画共用。", MessageType.None);
            Header("抽取卡池    /    pool-entries.csv");
            for (int i = 0; i < m_draft.pools.Length; i++)
            {
                using var line = new EditorGUILayout.HorizontalScope();
                var pool = m_draft.pools[i];
                pool[0] = Choice("卡池", pool[0], m_store.PoolKeys, "Pool");
                GUILayout.Label("权重", GUILayout.Width(38));
                pool[2] = EditorGUILayout.TextField(pool[2], GUILayout.Width(80));
                if (GUILayout.Button("移除", GUILayout.Width(54))) { ArrayUtility.RemoveAt(ref m_draft.pools, i); Edited(); }
            }
            var free = m_store.PoolKeys.Except(m_draft.pools.Select(r => r[0])).ToArray();
            using (new EditorGUI.DisabledScope(free.Length == 0))
                if (GUILayout.Button("＋ 加入卡池")) { ArrayUtility.Add(ref m_draft.pools, new[] { free[0], m_draft.Id, "100" }); Edited(); }
            Header("特殊材质资格");
            m_draft.colorful = EditorGUILayout.Toggle("炫彩", m_draft.colorful);
            m_draft.goldOutline = EditorGUILayout.Toggle("金色描边", m_draft.goldOutline);
        }

        void Artwork()
        {
            Header("卡图目录    /    all-cards.csv");
            m_draft.sourcePool = Choice("原画目录", m_draft.sourcePool, m_store.Sources, "Pool");
            EditorGUILayout.HelpBox("文件名使用图片编号。中文 JPG 放在对应卡图目录，英文 JPG 放在其 en 子目录。", MessageType.None);
            Header("异画    /    card-art-variants.csv");
            for (int i = 0; i < m_draft.art.Length; i++)
            {
                using var line = new EditorGUILayout.HorizontalScope();
                var row = m_draft.art[i];
                row[1] = EditorGUILayout.TextField("图片编号", row[1]);
                int source = EditorGUILayout.Popup(Array.IndexOf(m_store.Sources, row[2]), m_terms.Labels("Pool", m_store.Sources), GUILayout.Width(144));
                row[2] = m_store.Sources[source];
                if (GUILayout.Button("预览", GUILayout.Width(48))) m_art = i + 1;
                if (GUILayout.Button("移除", GUILayout.Width(48)))
                {
                    ArrayUtility.RemoveAt(ref m_draft.art, i); m_art = 0; Edited();
                }
            }
            if (GUILayout.Button("＋ 新增异画"))
            {
                ArrayUtility.Add(ref m_draft.art, new[] { m_draft.Id, "", m_draft.sourcePool });
                m_art = m_draft.art.Length; Edited();
            }
            Header("Spine 召唤演出");
            bool current = m_draft.cutins.Length > 0;
            if (EditorGUILayout.Toggle("启用专属动画", current) != current)
            {
                m_draft.cutins = current ? Array.Empty<CardCutinSpec>() :
                    new[] { new CardCutinSpec { cardId = m_draft.Id, skeleton = "", sourceFolder = "", animation = "animation" } };
                Edited();
            }
            foreach (var cutin in m_draft.cutins)
            {
                var asset = AssetDatabase.LoadMainAssetAtPath(cutin.skeleton);
                var next = EditorGUILayout.ObjectField("骨骼资源", asset, typeof(Spine.Unity.SkeletonDataAsset), false);
                if (next != asset) cutin.skeleton = AssetDatabase.GetAssetPath(next);
                cutin.animation = EditorGUILayout.TextField("动画名", cutin.animation);
                EditorGUILayout.SelectableLabel(cutin.skeleton, EditorStyles.miniLabel, GUILayout.Height(20));
            }
        }

        void Preview()
        {
            float width = Mathf.Clamp(position.width * .25f, 257, 342);
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(width));
            using var scroll = new EditorGUILayout.ScrollViewScope(m_previewScroll);
            m_previewScroll = scroll.scrollPosition;
            using var labels = new LabelSize(55);
            var arts = m_draft.Artwork.ToArray();
            var names = arts.Select((a, i) => (i == 0 ? "原画 " : "异画 ") + a.Id).ToArray();
            Header("卡面预览");
            m_art = EditorGUILayout.Popup("图片", m_art, names);
            m_english = EditorGUILayout.Popup("语言", m_english ? 1 : 0, new[] { "中文", "English" }) == 1;
            m_rarity = EditorGUILayout.Popup("材质", m_rarity, MaterialNames);
            m_context = (CardDisplayContext)EditorGUILayout.Popup("界面", (int)m_context,
                m_terms.Labels("CardDisplayContext", Enum.GetNames(typeof(CardDisplayContext))));
            var profile = m_visuals.Profile(m_context);
            var art = arts[m_art];
            var path = CardDraft.ImagePath(art.Pool, art.Id, m_english);
            var rect = GUILayoutUtility.GetAspectRect(704f / 1024, GUILayout.Width(width - 28));
            if (CardDraft.ValidId(art.Id) && File.Exists(path))
            {
                var image = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (m_rarity == 0) GUI.DrawTexture(rect, image, ScaleMode.ScaleToFit);
                else EditorGUI.DrawPreviewTexture(rect, image, m_visuals.Material(m_rarity), ScaleMode.ScaleToFit);
                if (profile.ShowLimit && m_draft.limit < 3)
                {
                    var icon = m_visuals.Limit(m_draft.limit);
                    var bounds = icon.textureRect;
                    GUI.DrawTextureWithTexCoords(new Rect(rect.position, Vector2.one * 31), icon.texture,
                        new Rect(bounds.x / icon.texture.width, bounds.y / icon.texture.height,
                            bounds.width / icon.texture.width, bounds.height / icon.texture.height));
                }
                if (GUI.Button(rect, GUIContent.none, GUIStyle.none)) EditorGUIUtility.PingObject(image);
            }
            else GUI.Box(rect, "等待卡图资源");
            EditorGUILayout.LabelField(path, EditorStyles.wordWrappedMiniLabel);
            GUILayout.Space(5);
            EditorGUILayout.LabelField(m_draft.text[0][m_english ? 2 : 1], EditorStyles.boldLabel);
            EditorGUILayout.LabelField(m_draft.text[2][m_english ? 2 : 1], EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField(m_terms.Label("CardArtQuality", profile.Quality.ToString()) + "   ·   " + Limits[m_draft.limit]
                + "   ·   " + m_terms.Label("CardCountMode", profile.Count.ToString()), EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("定位展示预设")) Selection.activeObject = m_visuals;
        }
    }
}
