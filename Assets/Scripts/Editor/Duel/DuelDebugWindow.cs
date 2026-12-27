using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AChen.Duel.Client;
using AChen.Duel.ClientTesting;
using AChen.Duel.Core;
using Cysharp.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Placement = AChen.Duel.ClientTesting.DuelDebugScenario.Placement;
using DuelSessionMode = AChen.Duel.Presentation.DuelSessionMode;

namespace AChen.Duel.Editor
{
    public sealed partial class DuelDebugWindow : EditorWindow
    {
        const string Layout = "Assets/Scripts/Editor/Duel/DuelDebugWindow.uxml";
        const string PreviousStart = "AChen.Duel.Debug.StartScene";
        static readonly string[] Pages = { "edit", "ability", "chain", "replay" };
        static readonly string[] Seats = { "P1", "P2" };
        static readonly string[] NormalUses = { "自动", "可用", "已用" };
        static readonly string[] Phases = { "抽卡", "准备", "主要 1", "战斗", "主要 2", "结束" };
        static readonly string[] Zones = { "主卡组", "手牌", "怪兽区", "魔陷区", "场地区", "墓地", "除外", "额外卡组", "额外怪兽区", "超量素材" };
        static readonly string[] Positions = { "盖放", "攻击表示", "守备表示", "盖放怪兽", "表侧表示" };
        static readonly string[] Methods = { "通常", "反转", "效果", "手续", "融合", "同调", "超量", "连接", "假面变化", "接触" };
        static DuelCardCatalog Catalog => DuelCardCatalog.CreateDefault();
        static bool Live => EditorApplication.isPlaying && DuelDebugScenario.Running &&
            DuelClientSession.Instance.Mode == DuelSessionMode.Offline &&
            SceneManager.GetActiveScene().name == AddressKeys.Scene.BattleScene;
        [SerializeField] DuelDebugScenario m_draft = new();
        [SerializeField] int m_selected, m_seat, m_tab;
        [SerializeField] DuelZone m_zone = DuelZone.Hand;
        [SerializeField] bool m_initial = true;
        bool m_loading;
        VisualElement Element(string name) => rootVisualElement.Q(name);
        T Field<T>(string name) where T : VisualElement => rootVisualElement.Q<T>(name);
        string Status { set => Field<Label>("status").text = value; }

        [MenuItem("Tools/决斗调试")]
        public static void Open()
        {
            var window = GetWindow<DuelDebugWindow>("决斗调试");
            window.minSize = new Vector2(990, 570);
            window.Show();
        }

        [InitializeOnLoadMethod]
        static void ObservePlay()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state is PlayModeStateChange.EnteredEditMode or PlayModeStateChange.EnteredPlayMode)
                {
                    string previous = SessionState.GetString(PreviousStart, "-");
                    if (previous != "-")
                    {
                        EditorSceneManager.playModeStartScene = previous.Length > 0
                            ? AssetDatabase.LoadAssetAtPath<SceneAsset>(previous) : default;
                        SessionState.EraseString(PreviousStart);
                    }
                }
                if (state == PlayModeStateChange.EnteredEditMode)
                {
                    DuelDebugScenario.ClearQueue();
                    DuelDebugScenario.Reset();
                }
            };
        }

        void CreateGUI()
        {
            rootVisualElement.Clear();
            AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Layout).CloneTree(rootVisualElement);
            if (m_initial)
            {
                m_initial = false;
                m_draft = DuelDebugScenario.Example();
                m_selected = m_draft.Cards[0].Key;
            }
            for (int i = 0; i < Pages.Length; i++)
            {
                int tab = i;
                Field<Button>(Pages[i] + "Tab").clicked += () => Show(tab);
            }
            Field<Button>("empty").clicked += () => Replace(new DuelDebugScenario());
            Field<Button>("example").clicked += () => Replace(DuelDebugScenario.Example());
            Field<Button>("save").clicked += () => Safely(() => Save(m_draft));
            Field<Button>("load").clicked += () => Safely(Load);
            Field<Button>("run").clicked += () => Run().Forget();
            Field<Button>("capture").clicked += () => Replace(DuelDebugScenario.Capture(DuelDebugScenario.LiveEngine.State));
            Field<TextField>("search").RegisterValueChangedCallback(_ => Library());
            Field<TextField>("filter").RegisterValueChangedCallback(_ => RefreshMonitor());
            Field<Toggle>("linksOnly").RegisterValueChangedCallback(_ => RefreshHistory());
            Field<Button>("copy").clicked += () => EditorGUIUtility.systemCopyBuffer = string.Join("\n", Events());
            AddChoice(Element("addFilters"), "加入方", Seats, m_seat, value => m_seat = value);
            AddChoice(Element("addFilters"), "放置区", Zones, (int)m_zone, value => { m_zone = (DuelZone)value; Library(); });
            Library();
            Globals();
            Draft();
            Show(m_tab);
            Element("duelDebugger").schedule.Execute(Poll).Every(200);
        }

        void Show(int tab)
        {
            m_tab = tab;
            for (int i = 0; i < Pages.Length; i++)
            {
                Element(Pages[i] + "Page").EnableInClassList("hide", i != tab);
                Element(Pages[i] + "Tab").EnableInClassList("active", i == tab);
            }
            Element("replayPage").Clear();
            if (tab == 3) ReplayTimelineInspector.Build(Element("replayPage"));
            Status = tab switch
            {
                0 => "用离线引擎启动场面。重新启动会套用左侧草稿，游戏里的重置会恢复本局的初始场面。",
                1 => "未启动调试局时按编辑草稿诊断。运行中读取离线引擎的当前状态。",
                2 => "连锁与事件只记录从这里启动的离线对局。",
                _ => "回放场面只还原卡片位置及双方基础状态，临时效果和未完成的连锁不随场面保存。"
            };
            if (tab == 1) RefreshMonitor(true);
            if (tab == 2) RefreshHistory();
            Poll();
        }

        void Replace(DuelDebugScenario draft)
        {
            m_draft = draft;
            m_selected = draft.Cards.Select(c => c.Key).FirstOrDefault();
            Globals();
            Draft();
            Status = "已更新草稿。启动离线对局后生效。";
        }

        static void Save(DuelDebugScenario draft)
        {
            string error = draft.Validate(editing: true);
            if (error.Length > 0) throw new InvalidDataException(error);
            string path = EditorUtility.SaveFilePanel("保存离线场面", "Tools/Duel", "duel-scene", "json");
            if (path.Length > 0) File.WriteAllText(path, JsonUtility.ToJson(draft, true));
        }

        public static void SaveBoard(DuelSeatDto first, DuelSeatDto second)
        {
            try
            {
                var draft = DuelDebugScenario.Capture(first, second);
                if (EditorUtility.DisplayDialog("另存为离线场面",
                    "导出双方已知卡牌、格位、素材、回合阶段与生命值。主卡组按卡号排列，未保留原顺序。盖放回合、召唤经历、临时效果和未完成的连锁需重新设置或触发。",
                    "选择保存位置", "取消")) Save(draft);
            }
            catch (Exception error) { EditorUtility.DisplayDialog("无法导出当前回放场面", error.Message, "关闭"); }
        }

        void Load()
        {
            string path = EditorUtility.OpenFilePanel("载入离线场面", "Tools/Duel", "json");
            if (path.Length == 0) return;
            var draft = JsonUtility.FromJson<DuelDebugScenario>(File.ReadAllText(path));
            string error = draft.Validate(editing: true);
            if (error.Length > 0) throw new InvalidDataException(error);
            Replace(draft);
            Status = "已读取 " + Path.GetFileName(path);
        }

        void Safely(Action action)
        {
            try { action(); }
            catch (Exception e) { Status = e.Message; }
        }

        async UniTask Run()
        {
            if (m_loading || EditorApplication.isPlayingOrWillChangePlaymode && !Live) return;
            string error = m_draft.Validate();
            if (error.Length > 0) { Status = error; return; }
            m_draft.Queue();
            if (!EditorApplication.isPlaying)
            {
                SessionState.SetString(PreviousStart, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
                EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/PreInit.unity");
                EditorApplication.EnterPlaymode();
                return;
            }
            m_loading = true;
            try { await SceneLoader.ReloadScene(AddressKeys.Scene.BattleScene); }
            catch (Exception exception) { DuelDebugScenario.ClearQueue(); Status = exception.Message; }
            finally { m_loading = false; }
        }

        static DropdownField AddChoice(VisualElement container, string caption, string[] choices, int index, Action<int> change)
        {
            var dropdown = new DropdownField(caption, choices.ToList(), index);
            dropdown.RegisterValueChangedCallback(_ => change(dropdown.index));
            container.Add(dropdown);
            return dropdown;
        }

        static void AddLabel(VisualElement container, string text, string style = "text")
        {
            var label = new Label(text);
            label.AddToClassList(style);
            container.Add(label);
        }

        static Button AddButton(VisualElement container, string caption, Action click)
        {
            var button = new Button(click) { text = caption };
            container.Add(button);
            return button;
        }

        static void AddToggle(VisualElement container, string caption, bool initial, Action<bool> change)
        {
            var toggle = new Toggle(caption) { value = initial };
            toggle.RegisterValueChangedCallback(evt => change(evt.newValue));
            container.Add(toggle);
        }

        void Globals()
        {
            var parent = Element("globals");
            parent.Clear();
            void Number(string label, int initial, Action<int> set)
            {
                var field = new IntegerField(label) { value = initial };
                field.RegisterValueChangedCallback(e => set(e.newValue));
                field.AddToClassList("data");
                parent.Add(field);
            }
            Number("回合", m_draft.Turn, value => m_draft.Turn = value);
            AddChoice(parent, "行动", Seats, m_draft.TurnPlayer, value => m_draft.TurnPlayer = value).AddToClassList("data");
            AddChoice(parent, "阶段", Phases, (int)m_draft.Phase, value => m_draft.Phase = (DuelPhase)value).AddToClassList("data");
            Number("P1 LP", m_draft.Life[0], value => m_draft.Life[0] = value);
            Number("P2 LP", m_draft.Life[1], value => m_draft.Life[1] = value);
            var seed = new LongField("种子") { value = m_draft.Seed };
            seed.RegisterValueChangedCallback(e => m_draft.Seed = e.newValue);
            seed.AddToClassList("data");
            parent.Add(seed);
            var summons = Element("summons");
            summons.Clear();
            void Usage(string label, DuelDebugScenario.NormalSummonUse value, Action<DuelDebugScenario.NormalSummonUse> set)
            {
                var field = AddChoice(summons, label, NormalUses, (int)value, i => set((DuelDebugScenario.NormalSummonUse)i));
                field.tooltip = "自动按本回合通常召唤或盖放到场上的怪兽判断。若该怪兽已离场，可手动设为已用。";
                field.AddToClassList("data");
            }
            Usage("P1 通召", m_draft.P1Normal, value => m_draft.P1Normal = value);
            Usage("P2 通召", m_draft.P2Normal, value => m_draft.P2Normal = value);
        }

        void Library()
        {
            var library = Element("library");
            library.Clear();
            int matches = 0;
            string search = Field<TextField>("search").value.Trim();
            bool Match(string name) => name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
            foreach (var card in Catalog.Cards.Where(c => Match(c.Name) || Match(c.CardId) || Match(c.Declaration.English) || Match(c.Declaration.Japanese)))
            {
                if (!Allows(card, m_zone)) continue;
                matches++;
                var button = AddButton(library, card.Name, () => Add(card));
                button.AddToClassList("item");
                button.tooltip = $"{card.CardId}   {card.Name}\n{card.MaterialText}\n{card.RulesText}";
            }
            if (matches == 0) AddLabel(library, "没有可加入该区域的匹配卡片。请更换放置区或搜索词。");
        }

        static bool Allows(CardDefinition card, DuelZone zone) => zone switch
        {
            DuelZone.Deck or DuelZone.Hand => !card.IsExtra,
            DuelZone.ExtraDeck => card.IsExtra,
            DuelZone.Monster or DuelZone.ExtraMonster => card.Kind == RuleCardKind.Monster,
            DuelZone.Field => card.SpellTrapType == RuleSpellTrapType.Field,
            _ => true
        };

        List<Placement> Hosts() => m_draft.Cards.Where(c => c.IsMonsterZone &&
            Catalog.Get(c.CardId).MonsterType == RuleMonsterType.Xyz).ToList();

        void Add(CardDefinition card)
        {
            var hosts = Hosts();
            if (m_zone == DuelZone.Material && hosts.Count == 0) { Status = "请先把一张超量怪兽放入场上的怪兽区。"; return; }
            int slot = 0, host = 0;
            if (m_zone == DuelZone.Material)
            {
                int selectedHost = m_draft.Cards.Where(c => c.Key == m_selected)
                    .Select(c => c.Zone == DuelZone.Material ? c.Host : c.Key).First();
                host = hosts.Any(c => c.Key == selectedHost) ? selectedHost : hosts[0].Key;
            }
            if (m_zone is DuelZone.Field or DuelZone.Monster or DuelZone.SpellTrap or DuelZone.ExtraMonster)
            {
                int count = Slots(m_zone);
                while (slot < count && m_draft.Cards.Any(c => c.Zone == m_zone && c.Slot == slot &&
                    (m_zone == DuelZone.ExtraMonster || c.Controller == m_seat))) slot++;
                if (slot == count) { Status = "该区域已满，请先移走一张卡。"; return; }
            }
            m_selected = m_draft.Add(card.CardId, m_seat, m_zone, slot, host).Key;
            Draft(true);
        }

        static int Slots(DuelZone zone) => zone switch { DuelZone.ExtraMonster => 2, DuelZone.Field => 1, _ => 5 };
        static string Location(DuelZone zone, int slot) => Zones[(int)zone] +
            (zone is DuelZone.Monster or DuelZone.ExtraMonster or DuelZone.SpellTrap ? $" {slot + 1}" : "");
        static string Name(Placement entry) => $"#{entry.Key}  {Catalog.Get(entry.CardId).Name}";

        void Draft(bool scroll = false)
        {
            Field<Label>("draftTitle").text = $"场面草稿  ·  {m_draft.Cards.Count} 张";
            var rows = Field<ScrollView>("draft");
            rows.Clear();
            Element("properties").Clear();
            foreach (var entry in m_draft.Cards)
            {
                string position = entry.IsField ? Positions[(int)entry.Position] : entry.Zone == DuelZone.Material ? $"→ #{entry.Host}" : "";
                var button = AddButton(rows, $"{Seats[entry.Controller]}　{Location(entry.Zone, entry.Slot)}　{position}\n{Name(entry)}",
                    () => { m_selected = entry.Key; Draft(); });
                button.AddToClassList("item");
                if (entry.Key != m_selected) continue;
                button.AddToClassList("active");
                Properties(entry);
                if (scroll) button.schedule.Execute(() => rows.ScrollTo(button));
            }
            Status = m_draft.Validate();
        }

        void Properties(Placement card)
        {
            var target = Element("properties");
            var printed = Catalog.Get(card.CardId);
            AddLabel(target, Name(card), "good");
            AddLabel(target, $"{card.CardId}  {printed.MaterialText}", "muted");
            AddChoice(target, "归属方", Seats, card.Owner, i => { card.Owner = i; if (!card.IsField) card.Controller = i; Draft(); });
            if (card.IsField) AddChoice(target, "控制方", Seats, card.Controller, i => { card.Controller = i; Draft(); });
            var zones = Enum.GetValues(typeof(DuelZone)).Cast<DuelZone>().Where(z => Allows(printed, z)).ToList();
            AddChoice(target, "区域", zones.Select(z => Zones[(int)z]).ToArray(), zones.IndexOf(card.Zone), i =>
            {
                var zone = zones[i];
                var hosts = Hosts().Where(c => c.Key != card.Key).ToList();
                if (zone == DuelZone.Material && hosts.Count == 0) { Draft(); Status = "场上没有可选的超量怪兽。"; return; }
                if (m_draft.Cards.Any(c => c.Host == card.Key) && zone is not DuelZone.Monster and not DuelZone.ExtraMonster)
                { Draft(); Status = "请先移走附属素材。"; return; }
                card.Zone = zone;
                card.ThisTurn = false;
                card.PriorSummonedTurn = 0;
                if (!card.IsField) card.Controller = card.Owner;
                card.Slot = 0;
                card.Host = zone == DuelZone.Material ? hosts[0].Key : 0;
                card.ProperlySummoned = card.IsMonsterZone;
                card.Position = card.IsMonsterZone ? CardPosition.FaceUpAttack :
                    zone is DuelZone.Graveyard or DuelZone.Material or DuelZone.Banished ? CardPosition.FaceUp : CardPosition.FaceDown;
                Draft();
            });
            if (card.IsField && card.Zone != DuelZone.Field)
                AddChoice(target, "格位", Enumerable.Range(1, Slots(card.Zone)).Select(i => i.ToString()).ToArray(),
                    card.Slot, i => { card.Slot = i; Draft(); });
            if (card.Zone == DuelZone.Material)
            {
                var hosts = Hosts();
                AddChoice(target, "宿主", hosts.Select(Name).ToArray(), hosts.FindIndex(c => c.Key == card.Host),
                    i => { card.Host = hosts[i].Key; Draft(); });
            }
            if ((card.IsField || card.Zone == DuelZone.Banished) && (!card.IsMonsterZone || printed.MonsterType != RuleMonsterType.Link))
            {
                var positions = card.IsMonsterZone ? new[] { CardPosition.FaceUpAttack, CardPosition.FaceUpDefense, CardPosition.FaceDownDefense }
                    : new[] { CardPosition.FaceUp, CardPosition.FaceDown };
                AddChoice(target, "表示", positions.Select(p => Positions[(int)p]).ToArray(), Array.IndexOf(positions, card.Position),
                    i => { card.Position = positions[i]; Draft(); });
            }
            if (card.IsField)
                AddToggle(target, card.IsMonsterZone ? "本回合出场" : "本回合盖放", card.ThisTurn, b => card.ThisTurn = b);
            if (printed.Kind == RuleCardKind.Monster && card.Zone is not DuelZone.Deck and not DuelZone.Hand and not DuelZone.ExtraDeck)
            {
                AddToggle(target, "正规出场", card.ProperlySummoned, b => card.ProperlySummoned = b);
                AddChoice(target, "出场方式", Methods, (int)card.Method, i => card.Method = (SummonMethod)i);
            }
            var actions = new VisualElement();
            actions.AddToClassList("row");
            actions.AddToClassList("section");
            target.Add(actions);
            int index = m_draft.Cards.IndexOf(card);
            void Move(int offset)
            {
                m_draft.Cards.RemoveAt(index);
                m_draft.Cards.Insert(index + offset, card);
                Draft(true);
            }
            AddButton(actions, "上移", () => Move(-1)).SetEnabled(index > 0);
            AddButton(actions, "下移", () => Move(1)).SetEnabled(index < m_draft.Cards.Count - 1);
            AddButton(actions, "移除", () =>
            {
                if (m_draft.Cards.Any(c => c.Host == card.Key)) { Status = "请先移走附属素材。"; return; }
                m_draft.Cards.Remove(card);
                m_selected = m_draft.Cards.Select(c => c.Key).FirstOrDefault();
                Draft();
            });
            RuleText(target, printed);
        }
    }
}
