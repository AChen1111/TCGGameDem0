using System.Collections.Generic;

namespace AChen.Duel.Presentation
{
    /// <summary>比较相邻可见场面。手牌、牌堆和叠放是互相影响位置的一组，单个槽位独立更新。</summary>
    public sealed class BattleBoardChanges
    {
        readonly HashSet<int> m_cards = new();
        readonly HashSet<int> m_appearance = new();
        readonly HashSet<int> m_hosts = new();
        readonly HashSet<ZoneRef> m_zones = new();
        readonly List<int> m_removed = new();
        DuelView m_last;
        public bool Full { get; private set; }
        public bool PhaseChanged { get; private set; }
        public bool HasChanges => Full || m_cards.Count != 0 || m_appearance.Count != 0;
        public bool HandsChanged => ZoneChanged(new ZoneRef(DuelZone.Hand, 0)) || ZoneChanged(new ZoneRef(DuelZone.Hand, 1));
        public bool ZoneChanged(ZoneRef zone) => Full || m_zones.Contains(zone);
        public bool CardChanged(CardView card) => Full || m_cards.Contains(card.InstanceId) || m_appearance.Contains(card.InstanceId);
        public bool LayoutChanged(CardView card) => Full || m_cards.Contains(card.InstanceId);
        public IReadOnlyList<int> Removed => m_removed;

        public void Reset(DuelView view)
        {
            Full = PhaseChanged = true;
            m_removed.Clear();
            m_last = view;
        }

        public void Compare(DuelView next, int movingId)
        {
            var previous = m_last;
            Full = false;
            PhaseChanged = next.Phase != previous.Phase || next.ActivePlayer != previous.ActivePlayer || next.Turn != previous.Turn;
            m_last = next;
            m_cards.Clear(); m_appearance.Clear(); m_zones.Clear(); m_hosts.Clear(); m_removed.Clear();
            for (int i = 0; i < previous.Cards.Count; ++i)
            {
                var old = previous.Cards[i];
                if (next.TryCard(old.InstanceId, out _)) continue;
                Mark(old);
                m_removed.Add(old.InstanceId);
            }
            for (int i = 0; i < next.Cards.Count; ++i)
            {
                var card = next.Cards[i];
                if (!previous.TryCard(card.InstanceId, out var old)) { Mark(card); continue; }
                if (card.InstanceId == movingId || !SameLayout(old, card))
                {
                    Mark(old); Mark(card);
                }
                else if (old.ArtId != card.ArtId || old.Rarity != card.Rarity ||
                         old.Negated != card.Negated || old.EffectAvailable != card.EffectAvailable ||
                         old.Attack != card.Attack || old.Defense != card.Defense || old.Level != card.Level)
                    m_appearance.Add(card.InstanceId);
            }
            for (int i = 0; i < next.Cards.Count; ++i)
            {
                var card = next.Cards[i];
                if (card.Zone.Kind == DuelZone.Material && m_hosts.Contains(card.HostInstanceId) ||
                    card.Zone.Kind is DuelZone.Hand or DuelZone.MainDeck or DuelZone.ExtraDeck && m_zones.Contains(card.Zone))
                    m_cards.Add(card.InstanceId);
            }
            MarkDifference(previous.AvailablePiles, next.AvailablePiles);
            MarkDifference(next.AvailablePiles, previous.AvailablePiles);
            if (previous.HasPendingAction) MarkZones(previous.PendingAction.Targets);
            if (next.HasPendingAction) MarkZones(next.PendingAction.Targets);
        }

        void Mark(CardView card)
        {
            m_cards.Add(card.InstanceId);
            m_zones.Add(card.Zone);
            if (card.MaterialCount != 0) m_hosts.Add(card.InstanceId);
            if (card.HostInstanceId != 0) m_hosts.Add(card.HostInstanceId);
        }
        void MarkDifference(IReadOnlyList<ZoneRef> from, IReadOnlyList<ZoneRef> to)
        {
            for (int i = 0; i < from.Count; i++)
            {
                int j = 0;
                while (j < to.Count && !from[i].Equals(to[j])) ++j;
                if (j == to.Count) m_zones.Add(from[i]);
            }
        }
        void MarkZones(IReadOnlyList<ZoneRef> zones)
        {
            for (int i = 0; i < zones.Count; ++i) m_zones.Add(zones[i]);
        }
        static bool SameLayout(CardView a, CardView b) =>
            a.Owner == b.Owner && a.Zone.Equals(b.Zone) && a.Position == b.Position &&
            a.Generation == b.Generation && a.Known == b.Known && a.Definition.CardId == b.Definition.CardId &&
            a.HostInstanceId == b.HostInstanceId && a.MaterialCount == b.MaterialCount;
    }
}
