using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AChen.Duel.Client;
using Cysharp.Threading.Tasks;
using Core = AChen.Duel.Core;

namespace AChen.Duel.Presentation
{
    /// <summary>回放按双席位可见轨道播放；切换视角保留同一表现步骤位置。</summary>
    public sealed class ReplayDuelSession : IDuelPresentationSource
    {
        sealed class Step
        {
            public DuelRoomDto Room;
            public DuelFrameDto Frame;
            public bool Attack;
            public int[] Impact;
            public DuelSeatDto Snapshot => Frame?.Snapshot ?? Room.Duel;
            public DuelEventDto[] Links = Array.Empty<DuelEventDto>();
            public int Attacker, Target;
        }

        // 服务端已经逐帧保存可见快照。只索引引用、卡片别名和演出状态，跳转时不重放前面的命令。
        sealed class Track
        {
            public readonly DuelRoomDto Initial;
            public readonly DuelNetworkProjection Projection;
            public readonly Step[] Frames;
            public readonly List<int> Turns = new() { 0 };
            public Track(DuelReplayTrackDto source)
            {
                Initial = source.InitialRoom;
                Projection = new DuelNetworkProjection(source.Seat);
                Frames = Steps(source).ToArray();
                int turn = Initial.Duel.Turn, attacker = 0, target = 0;
                var links = Array.Empty<DuelEventDto>();
                for (int i = 0; i < Frames.Length; ++i)
                {
                    var step = Frames[i];
                    if (step.Snapshot.Turn != turn)
                    {
                        Turns.Add(i + 1);
                        turn = step.Snapshot.Turn;
                    }
                    if (step.Frame != null)
                    {
                        var evt = step.Frame.Event;
                        Projection.Alias(evt);
                        if (evt.Kind == Core.DuelEventKind.AttackDeclared)
                        {
                            attacker = Projection.Handle(evt.AttackerViewCardId);
                            target = Projection.Handle(evt.TargetViewCardId);
                        }
                        if (evt.Kind is Core.DuelEventKind.TurnChanged or Core.DuelEventKind.PhaseChanged)
                            attacker = target = 0;
                        if (evt.LinkNumber > 0 && evt.Kind == Core.DuelEventKind.Activated)
                            links = links.Append(evt).ToArray();
                        if (evt.LinkNumber > 0 && evt.Kind is Core.DuelEventKind.Resolved or Core.DuelEventKind.Negated)
                            links = links.Where(x => x.ChainId != evt.ChainId || x.LinkNumber != evt.LinkNumber).ToArray();
                    }
                    step.Links = links;
                    step.Attacker = attacker;
                    step.Target = target;
                }
            }
        }
        readonly Dictionary<int, Track> m_tracks;
        Track Active => m_tracks[m_viewer];
        public int Position => m_cursor + 1;
        public int Length => Active.Frames.Length;
        public IReadOnlyList<int> TurnStarts => Active.Turns;
        public int TurnAt(int position) => position == 0 ? Active.Initial.Duel.Turn : Active.Frames[position - 1].Snapshot.Turn;
        public bool AtEnd => Position == Length;
        public string Progress => $"回合 {Current.Turn} · {Position}/{Length}";
        public void Seek(int position)
        {
            Paused = true;
            Restore(Math.Clamp(position, 0, Length));
        }
        public void StepBy(int delta) => Seek(Position + delta);
        public void JumpTurn(int delta)
        {
            int index = Active.Turns.BinarySearch(Position);
            if (index < 0) index = ~index - 1;
            Seek(Active.Turns[Math.Clamp(index + delta, 0, Active.Turns.Count - 1)]);
        }
#if UNITY_EDITOR
        public DuelSeatDto EditorSnapshot(int seat) => Position == 0 ? m_tracks[seat].Initial.Duel : m_tracks[seat].Frames[m_cursor].Snapshot;
#endif
        internal void RestoreChain(BattleChainView chain)
        {
            if (Position == 0) return;
            foreach (var evt in Active.Frames[m_cursor].Links)
                chain.Add(new DuelViewChange(DuelChangeKind.Effect, Current, m_projection.Handle(evt.ViewCardId))
                    { DefinitionId = evt.DefinitionId, ArtId = evt.ArtId, Rarity = evt.Rarity,
                        ChainId = evt.ChainId, LinkNumber = evt.LinkNumber });
        }
        DuelNetworkProjection m_projection;
        DuelRoomDto m_room;
        DuelSeatDto m_display;
        int m_viewer, m_cursor = -1;
        bool m_animating, m_completed, m_started;
        float m_delay;
        public bool Paused { get; private set; }
        static readonly float[] s_playbackSpeeds = { 1f, 2f, 4f, 8f, 16f, 32f };
        int m_speedIndex;
        public float PlaybackSpeed => s_playbackSpeeds[m_speedIndex];
        public void CyclePlaybackSpeed()
        {
            m_speedIndex = (m_speedIndex + 1) % s_playbackSpeeds.Length;
            Notify(DuelChangeKind.ReplayControl);
        }
        public DuelView Current { get; private set; }
        public DuelSessionMode Mode => DuelSessionMode.Replay;
        public string OperationHint
        {
            get
            {
                if (Current.Finished) return Current.Outcome;
                if (Paused) return "回放已暂停";
                if (m_animating) return m_display.Chain.Length > 0 ? "回放：正在播放连锁与效果处理" : "回放：正在播放对局表现";
                if (m_display.WaitingSeat != m_viewer) return "回放：对手正在操作";
                if (m_display.Decision != null) return "回放：" + m_display.Decision.Prompt;
                return "回放：本方正在操作";
            }
        }
        public IEnumerable<DuelCardSpec> Definitions => m_projection.Definitions;
        public bool HasAttackPreview => false;
        public int AttackPreviewSource => 0;
        public int AttackPreviewTarget => 0;
        public int DeclaredAttacker { get; private set; }
        public int DeclaredTarget { get; private set; }
        public event Action<DuelViewChange> Changed = delegate { };
        public ReplayDuelSession(DuelReplayDto replay)
        {
            m_viewer = replay.Summary.LocalSeat;
            m_tracks = replay.Tracks.ToDictionary(t => t.Seat, t => new Track(t));
            m_projection = Active.Projection; m_room = Active.Initial; m_display = m_room.Duel; Rebuild();
        }
        static IEnumerable<Step> Steps(DuelReplayTrackDto track)
        {
            foreach (var notice in track.Frames)
            {
                var attacked = false; int[] attackLife = null;
                foreach (var frame in notice.Frames)
                {
                    var evt = frame.Event;
                    if (!attacked && evt.AttackerViewCardId.Length != 0 && evt.ImpactLifePoints.Length == 2 &&
                        (evt.Kind == Core.DuelEventKind.Damaged || evt.Kind == Core.DuelEventKind.BattleStepChanged && evt.Amount == (int)Core.BattleStep.AfterCalculation))
                    {
                        var impact = notice.Frames.Last(f => f.Event.AttackerViewCardId == evt.AttackerViewCardId &&
                            (f.Event.Kind == Core.DuelEventKind.Damaged || f.Event.Kind == Core.DuelEventKind.BattleStepChanged && f.Event.Amount == (int)Core.BattleStep.AfterCalculation));
                        attackLife = impact.Event.ImpactLifePoints;
                        yield return new Step { Room = notice.Room, Frame = frame, Attack = true, Impact = attackLife };
                        attacked = true;
                    }
                    yield return new Step { Room = notice.Room, Frame = frame,
                        Impact = attacked && evt.Kind == Core.DuelEventKind.Damaged && evt.AttackerViewCardId.Length != 0 ? attackLife : null };
                }
                yield return new Step { Room = notice.Room };
            }
        }
        void Rebuild()
        {
            Current = m_projection.View(m_display, m_room, m_animating, true, m_room.RemainingSeconds.Select(s => (float)s).ToArray(),
                DuelSelectionView.Empty, PendingActionView.Empty);
            if (Position == 0) { DeclaredAttacker = DeclaredTarget = 0; return; }
            var step = Active.Frames[m_cursor];
            DeclaredAttacker = Current.TryCard(step.Attacker, out _) ? step.Attacker : 0;
            DeclaredTarget = DeclaredAttacker != 0 && Current.TryCard(step.Target, out _) ? step.Target : 0;
            if (!m_animating && step.Impact != null)
                Current = Current.WithLife(new[] { step.Impact[m_viewer], step.Impact[1 - m_viewer] });
        }
        void Notify(DuelChangeKind kind) => Changed(new DuelViewChange(kind, Current));
        public DuelCardSpec DefinitionForInstance(int id) => Current.Card(id).Definition;
        public void Start() { m_started = true; Advance(); }
        public void TogglePause()
        {
            if (AtEnd && Length > 0) { Paused = false; Restore(0); return; }
            Paused = !Paused;
            Notify(DuelChangeKind.ReplayControl);
            if (!Paused && m_completed && m_delay <= 0) Advance();
        }
        public void SwitchView()
        {
            m_viewer = 1 - m_viewer;
            Restore(Position);
        }
        void Restore(int position)
        {
            m_cursor = position - 1;
            m_projection = Active.Projection;
            m_room = position == 0 ? Active.Initial : Active.Frames[m_cursor].Room;
            m_display = position == 0 ? m_room.Duel : Active.Frames[m_cursor].Snapshot;
            m_animating = false; m_completed = true; m_delay = .15f;
            Rebuild(); Notify(DuelChangeKind.Reset);
        }
        public void Tick(float delta)
        {
            if (!m_started || Paused || !m_completed || AtEnd) return;
            m_delay -= delta * PlaybackSpeed;
            if (m_delay <= 0) Advance();
        }
        public void FinishPresentation()
        {
            m_completed = true;
            if (Paused)
            { m_animating = false; Rebuild(); Notify(DuelChangeKind.State); return; }
            Advance();
        }
        void Advance()
        {
            if (Paused) return;
            if (AtEnd)
            { m_animating = false; m_completed = true; Rebuild(); Notify(DuelChangeKind.AnimationCompleted); return; }
            var previous = Current; var step = Active.Frames[++m_cursor];
            m_room = step.Room; m_completed = false;
            if (step.Frame == null)
            {
                m_display = m_room.Duel; m_animating = false; m_completed = true; m_delay = .65f;
                Rebuild(); Notify(DuelChangeKind.AnimationCompleted); return;
            }
            m_display = step.Frame.Snapshot; m_animating = true; Rebuild();
            var evt = step.Frame.Event;
            if (step.Attack)
            {
                Current = Current.WithLife(previous.Players.Select(p => p.LP).ToArray());
                Changed(new DuelViewChange(DuelChangeKind.Attack, Current, m_projection.Handle(evt.AttackerViewCardId))
                {
                    AttackerId = m_projection.Handle(evt.AttackerViewCardId), TargetId = m_projection.Handle(evt.TargetViewCardId),
                    ImpactLifePoints = new[] { step.Impact[m_viewer], step.Impact[1 - m_viewer] }
                });
            }
            else
            {
                if (step.Impact != null) Current = Current.WithLife(new[] { step.Impact[m_viewer], step.Impact[1 - m_viewer] });
                Changed(m_projection.Change(step.Frame, Current, previous));
            }
        }
        public void PresentImpact(IReadOnlyList<int> life) { Current = Current.WithLife(life); Notify(DuelChangeKind.LifePoints); }
        public UniTask<ZonePreviewCard[]> PreviewZoneAsync(ZoneRef zone, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (zone.Kind == DuelZone.MainDeck && zone.Player == 0)
                return UniTask.FromResult(DuelNetworkProjection.PreviewMainDeck(m_display));
            return UniTask.FromResult(Current.InZone(zone).Select(c =>
                new ZonePreviewCard(c.InstanceId, c.Definition.CardId, c.Known, 1, c.ArtId, c.Rarity)).ToArray());
        }
        public void Submit(DuelInputCommand command)
        { if (command is AnimationCompleted) FinishPresentation(); }
    }
}
