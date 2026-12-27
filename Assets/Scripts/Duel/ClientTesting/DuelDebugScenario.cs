#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using AChen.Duel.Client;
using AChen.Duel.Core;
using AChen.Networking;
using UnityEditor;
using UnityEngine;
using LocalDuelSession = AChen.Duel.Presentation.LocalDuelSession;
using DuelPlayerView = AChen.Duel.Presentation.DuelPlayerView;
using DuelCardSpec = AChen.Duel.Presentation.DuelCardSpec;

namespace AChen.Duel.ClientTesting
{
    /// <summary>编辑器离线场面。卡片的键只在本文件内使用，载入时重新分配引擎实例。</summary>
    [Serializable]
    public sealed class DuelDebugScenario
    {
        public enum NormalSummonUse { Automatic, Available, Used }

        [Serializable]
        public sealed class Placement
        {
            public int Key, Owner, Controller, Slot, Host;
            public string CardId;
            public DuelZone Zone;
            public CardPosition Position;
            public bool ThisTurn, ProperlySummoned;
            public int PriorSummonedTurn;
            public SummonMethod Method;
            public bool IsMonsterZone => Zone is DuelZone.Monster or DuelZone.ExtraMonster;
            public bool IsField => IsMonsterZone || Zone is DuelZone.Field or DuelZone.SpellTrap;
        }

        public int Turn = 2;
        public int TurnPlayer;
        public DuelPhase Phase = DuelPhase.Main1;
        public int[] Life = { 8000, 8000 };
        public NormalSummonUse P1Normal, P2Normal;
        public long Seed = 1;
        public List<Placement> Cards = new();

        public Placement Add(string id, int seat, DuelZone zone, int slot = 0, int host = 0)
        {
            var entry = new Placement { Key = Cards.Count == 0 ? 1 : Cards.Max(c => c.Key) + 1, Owner = seat,
                Controller = seat, CardId = id, Zone = zone, Slot = slot, Host = host };
            entry.Position = entry.IsMonsterZone ? CardPosition.FaceUpAttack
                : zone is DuelZone.Graveyard or DuelZone.Banished or DuelZone.Material ? CardPosition.FaceUp : CardPosition.FaceDown;
            entry.ProperlySummoned = entry.IsMonsterZone;
            entry.Method = DuelCardCatalog.CreateDefault().Get(id).MonsterType switch
            {
                RuleMonsterType.Link => SummonMethod.Link, RuleMonsterType.Xyz => SummonMethod.Xyz,
                RuleMonsterType.Synchro => SummonMethod.Synchro, RuleMonsterType.Fusion => SummonMethod.Fusion,
                _ => SummonMethod.Normal
            };
            Cards.Add(entry);
            return entry;
        }

        public static DuelDebugScenario Example()
        {
            var scene = new DuelDebugScenario();
            scene.Add("37351133", 0, DuelZone.Monster, 1);
            scene.Add("37351133", 0, DuelZone.Monster, 3);
            scene.Add("66011101", 0, DuelZone.ExtraDeck);
            scene.Add("41420027", 1, DuelZone.SpellTrap, 2);
            scene.Add("49299410", 0, DuelZone.SpellTrap, 0);
            foreach (int seat in new[] { 0, 1 })
            {
                scene.Add("37351133", seat, DuelZone.Deck);
                scene.Add("49299410", seat, DuelZone.Deck);
            }
            return scene;
        }

        public string Validate(bool editing = false)
        {
            if (Turn < 1 || TurnPlayer is < 0 or > 1 || !Enum.IsDefined(typeof(DuelPhase), Phase)) return "回合、行动方或阶段无效";
            if (!Enum.IsDefined(typeof(NormalSummonUse), P1Normal) || !Enum.IsDefined(typeof(NormalSummonUse), P2Normal))
                return "本回合通常召唤状态无效";
            if (Life.Length != 2 || !editing && Life.Any(lp => lp <= 0)) return "双方生命值须大于零";
            if (Cards.Count == 0) return "请先添加卡片";
            var catalog = DuelCardCatalog.CreateDefault();
            var used = new HashSet<(int, DuelZone, int)>();
            var keys = new HashSet<int>();
            foreach (var entry in Cards)
            {
                if (entry.Key <= 0 || !keys.Add(entry.Key)) return "卡片编号须为不重复的正数";
                if (!catalog.Cards.Any(c => c.CardId == entry.CardId)) return $"未收录卡片 {entry.CardId}";
                var card = catalog.Get(entry.CardId);
                if (entry.Owner is < 0 or > 1 || entry.Controller is < 0 or > 1 ||
                    !Enum.IsDefined(typeof(DuelZone), entry.Zone) || !Enum.IsDefined(typeof(CardPosition), entry.Position))
                    return $"{card.Name} 的席位、区域或表示形式无效";
                if (entry.IsField)
                {
                    int count = entry.Zone switch { DuelZone.Field => 1, DuelZone.ExtraMonster => 2, _ => 5 };
                    if (entry.Slot < 0 || entry.Slot >= count) return $"{card.Name} 的格位超出区域范围";
                    int seat = entry.Zone == DuelZone.ExtraMonster ? -1 : entry.Controller;
                    if (!used.Add((seat, entry.Zone, entry.Slot))) return $"{card.Name} 所在格已有卡片";
                }
                if (entry.IsMonsterZone && (card.Kind != RuleCardKind.Monster ||
                    entry.Position is CardPosition.FaceDown or CardPosition.FaceUp ||
                    card.MonsterType == RuleMonsterType.Link && entry.Position != CardPosition.FaceUpAttack))
                    return $"{card.Name} 不能以此形式放入怪兽区";
                if (entry.Zone == DuelZone.Field && card.SpellTrapType != RuleSpellTrapType.Field)
                    return $"{card.Name} 不是场地魔法";
                if (entry.Zone == DuelZone.ExtraDeck && !card.IsExtra ||
                    entry.Zone is DuelZone.Hand or DuelZone.Deck && card.IsExtra)
                    return $"{card.Name} 不属于当前牌组或手牌区域";
                if (entry.Zone == DuelZone.Material && !Cards.Any(host => host.Key == entry.Host && host.IsMonsterZone &&
                    catalog.Get(host.CardId).MonsterType == RuleMonsterType.Xyz)) return $"{card.Name} 的素材宿主须为场上超量怪兽";
            }
            return "";
        }

        int NormalSummons(int seat) => (seat == 0 ? P1Normal : P2Normal) switch
        {
            NormalSummonUse.Used => 1,
            NormalSummonUse.Available => 0,
            _ => Cards.Any(c => c.Owner == seat && c.IsMonsterZone && c.ThisTurn && c.Method == SummonMethod.Normal) ? 1 : 0
        };

        public DuelEngine CreateEngine()
        {
            string error = Validate();
            if (error.Length > 0) throw new InvalidOperationException(error);
            var catalog = DuelCardCatalog.CreateDefault();
            var start = new DuelStartRecord { FirstPlayer = TurnPlayer, Seed = unchecked((ulong)Seed), Shuffle = false, OpeningHand = 0 };
            // 用正常开局流程创建实例，之后直接还原位置，不产生移动或召唤的诱发事件。
            var ordered = Cards.OrderBy(c => c.Owner).ThenBy(c => catalog.Get(c.CardId).IsExtra).ToArray();
            for (int seat = 0; seat < 2; seat++)
            {
                var own = ordered.Where(c => c.Owner == seat);
                start.MainDecks[seat] = own.Where(c => !catalog.Get(c.CardId).IsExtra).Select(c => c.CardId).ToArray();
                start.ExtraDecks[seat] = own.Where(c => catalog.Get(c.CardId).IsExtra).Select(c => c.CardId).ToArray();
            }
            var engine = new DuelEngine(catalog, DuelRulePackage.CreateDefault(catalog).Freeze(start));
            var state = engine.State;
            state.Turn = Turn;
            state.Phase = Phase;
            state.Window = Phase is DuelPhase.Main1 or DuelPhase.Main2 or DuelPhase.Battle ? TimingWindow.Open : TimingWindow.FastResponse;
            for (int seat = 0; seat < 2; seat++)
            {
                state.Players[seat].LifePoints = Life[seat];
                state.Players[seat].NormalSummonsThisTurn = NormalSummons(seat);
                state.Players[seat].Deck.Clear();
                state.Players[seat].ExtraDeck.Clear();
            }
            var byKey = ordered.Select((entry, index) => (entry.Key, Card: state.Cards[index])).ToDictionary(e => e.Key, e => e.Card);
            state.Cards = Cards.Select(c => byKey[c.Key]).ToList();
            foreach (var entry in Cards)
            {
                var card = byKey[entry.Key];
                card.Zone = entry.Zone;
                card.Controller = entry.Controller;
                card.Slot = entry.Slot;
                card.Position = entry.Position;
                card.ProperlySummoned = entry.ProperlySummoned;
                card.SummonMethod = entry.Method;
                if (entry.IsMonsterZone)
                    card.SummonedTurn = entry.ThisTurn ? Turn :
                        entry.PriorSummonedTurn > 0 && entry.PriorSummonedTurn < Turn ? entry.PriorSummonedTurn : Turn - 1;
                if (entry.ThisTurn && entry.IsField && card.Position is CardPosition.FaceDown or CardPosition.FaceDownDefense) card.SetTurn = Turn;
                if (card.Zone == DuelZone.Deck) state.Players[card.Owner].Deck.Add(card.InstanceId);
                if (card.Zone == DuelZone.ExtraDeck) state.Players[card.Owner].ExtraDeck.Add(card.InstanceId);
                if (card.Zone == DuelZone.Material)
                {
                    var host = byKey[entry.Host];
                    host.Materials.Add(card.InstanceId);
                    host.SummonMaterialDefinitions.Add(card.DefinitionId);
                    card.HostInstanceId = host.InstanceId;
                }
            }
            engine.RefreshCharacteristics();
            return engine;
        }

        public static DuelDebugScenario Capture(DuelState state)
        {
            NormalSummonUse Usage(int seat) => state.Players[seat].NormalSummonsThisTurn > 0
                ? NormalSummonUse.Used : NormalSummonUse.Available;
            var scene = new DuelDebugScenario { Turn = state.Turn, Phase = state.Phase, TurnPlayer = state.TurnPlayer,
                P1Normal = Usage(0), P2Normal = Usage(1),
                Seed = unchecked((long)state.RandomState), Life = state.Players.Select(p => p.LifePoints).ToArray() };
            var deckOrder = state.Players.SelectMany(p => p.Deck).ToList();
            foreach (var card in state.Cards.OrderBy(c => deckOrder.IndexOf(c.InstanceId)))
                scene.Cards.Add(new Placement { Key = card.InstanceId, Owner = card.Owner, Controller = card.Controller,
                    CardId = card.DefinitionId, Zone = card.Zone, Slot = card.Slot, Position = card.Position,
                    ThisTurn = card.SetTurn == state.Turn || card.SummonedTurn == state.Turn,
                    PriorSummonedTurn = card.SummonedTurn < state.Turn ? card.SummonedTurn : 0,
                    ProperlySummoned = card.ProperlySummoned, Method = card.SummonMethod, Host = card.HostInstanceId });
            return scene;
        }

        public static DuelDebugScenario Capture(DuelSeatDto first, DuelSeatDto second)
        {
            if (first.Seat == second.Seat || first.Turn != second.Turn || first.Revision != second.Revision)
                throw new InvalidOperationException("请选择同一时刻的两席回放");
            var scene = new DuelDebugScenario { Turn = first.Turn, Phase = first.Phase, TurnPlayer = first.TurnPlayer,
                Life = first.Players.Select(p => p.LifePoints).ToArray() };
            var seats = new[] { first, second };
            var slots = new Dictionary<(int, DuelZone, int), int>();
            foreach (var seat in seats)
            {
                foreach (string id in seat.MainDeckDefinitions) scene.Add(id, seat.Seat, DuelZone.Deck);
                foreach (var card in seat.Cards.Where(c => c.Controller == seat.Seat && c.Zone is not DuelZone.Deck and not DuelZone.Material))
                {
                    var entry = scene.Add(card.DefinitionId, seat.Seat, card.Zone, card.Slot);
                    entry.Owner = card.Owner;
                    entry.Position = card.Position;
                    if (entry.IsMonsterZone) slots.Add((entry.Controller, entry.Zone, entry.Slot), entry.Key);
                }
            }
            // 视图句柄各自独立，先在本席定位宿主，再按控制方与格位映射到场面编号。
            foreach (var seat in seats)
            foreach (var card in seat.Cards.Where(c => c.Controller == seat.Seat && c.Zone == DuelZone.Material))
            {
                if (!seat.Cards.Any(c => c.ViewCardId == card.HostViewCardId && c.Zone is DuelZone.Monster or DuelZone.ExtraMonster))
                    throw new InvalidOperationException("素材正在移动，请跳至叠放结束后再保存场面。");
                var host = seat.Cards.Single(c => c.ViewCardId == card.HostViewCardId);
                var entry = scene.Add(card.DefinitionId, seat.Seat, DuelZone.Material, host: slots[(host.Controller, host.Zone, host.Slot)]);
                entry.Owner = card.Owner;
            }
            return scene;
        }

        const string QueueKey = "AChen.Duel.Debug.Queued";
        public static bool IsQueued => SessionState.GetString(QueueKey, "").Length > 0;
        public static void ClearQueue() => SessionState.EraseString(QueueKey);
        public void Queue() => SessionState.SetString(QueueKey, JsonUtility.ToJson(this));
        public static DuelEngine LiveEngine { get; private set; }
        public static bool Running { get; private set; }
        public static long HistoryRevision { get; private set; }
        static readonly Queue<(bool Chain, string Text)> History = new();
        public static IEnumerable<string> Events(bool onlyChain) => History.Where(e => !onlyChain || e.Chain).Select(e => e.Text);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            Running = false;
            LiveEngine = default;
            HistoryRevision = 0;
            History.Clear();
        }

        internal static LocalDuelSession Consume(IEnumerable<DuelPlayerView> players)
        {
            var scene = JsonUtility.FromJson<DuelDebugScenario>(SessionState.GetString(QueueKey, ""));
            ClearQueue();
            var specs = scene.Cards.Select(c => c.CardId).Distinct().Select(id =>
            {
                CardCatalog.TryGet(id, out var row);
                return new DuelCardSpec(id, LocalGameConfiguration.Data.SourcePoolForArt(id), (CardKind)row.Kind,
                    (CardFrame)row.Frame, (CardSpellTrapType)row.SpellTrapType, (CardFlags)row.Flags);
            });
            var session = new LocalDuelSession(() =>
            {
                History.Clear();
                LiveEngine = scene.CreateEngine();
                return LiveEngine;
            }, specs, players);
            session.StepCompleted += Record;
            Running = true;
            return session;
        }

        static void Record(DuelStepResult result)
        {
            HistoryRevision++;
            if (!result.Accepted) History.Enqueue((false, $"第 {LiveEngine.State.Turn} 回合　拒绝操作　{result.Error}"));
            // 发动和结算事件的链节序号在 Emit 返回后填入，因此在整步完成后读取。
            foreach (var fact in result.Events)
            {
                string kind = fact.Kind switch
                {
                    DuelEventKind.Activated => "发动", DuelEventKind.Negated => fact.ActivationNegated ? "发动无效" : "效果无效",
                    DuelEventKind.Resolved => "结算", DuelEventKind.Summoned => "召唤", DuelEventKind.Destroyed => "破坏",
                    DuelEventKind.Moved => $"{fact.From} → {fact.To}", DuelEventKind.DecisionOpened => "等待选择",
                    DuelEventKind.Damaged => $"扣除 {fact.Amount} LP", DuelEventKind.Recovered => $"回复 {fact.Amount} LP",
                    _ => fact.Kind.ToString()
                };
                string card = fact.HasCard ? LiveEngine.Catalog.Get(fact.DefinitionId).Name : "";
                string link = fact.ChainId > 0 ? $"连锁 {fact.ChainId} / {fact.LinkNumber}　" : "";
                History.Enqueue((fact.ChainId > 0, $"T{fact.TurnAtEvent}　#{fact.Id}　{link}P{fact.Player + 1}　{kind}　{card}　{fact.Detail} {fact.DeclaredNameId}"));
            }
            while (History.Count > 500) History.Dequeue();
        }

        public static string Explain(DuelEngine engine, DuelCardState card, IAbilityHandler handler)
        {
            if (engine.State.Finished) return "本局已结束";
            string reason = engine.ActivationBlockReason(handler, card, card.Controller);
            if (reason.Length != 0) return reason;
            if (engine.State.WaitingSeat != card.Controller) return "当前由对手行动";
            return engine.QueryLegalActions(card.Controller).Any(a => a.Card.Equals(card.Ref) &&
                a.Kind == DuelCommandKind.Activate && a.AbilityId == handler.AbilityId) ? "" : "当前没有可选的发动模式";
        }

        public static IEnumerable<DuelEffectRecord> ActiveEffects(DuelEngine engine) => engine.ApplicableEffects();
    }
}
#endif
