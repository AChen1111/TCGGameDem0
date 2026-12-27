using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Presentation
{
    /// <summary>手牌顺序属于本地表现：保留现有成员次序，新进入成员追加，离手后再返回视为新进入。</summary>
    public sealed class BattleHandOrder
    {
        readonly List<int>[] m_seats = { new List<int>(), new List<int>() };
        public IReadOnlyList<int> Cards(int player) => m_seats[player];
        public int IndexOf(int player, int instanceId) => m_seats[player].IndexOf(instanceId);
        public int Count(int player) => m_seats[player].Count;
        public int[][] Capture() => m_seats.Select(seat => seat.ToArray()).ToArray();
        public void Clear() { foreach (var seat in m_seats) seat.Clear(); }
        readonly HashSet<int> m_members = new();
        readonly List<int>[] m_previous = { new(), new() };
        public IReadOnlyList<int> Previous(int player) => m_previous[player];
        public void Update(IReadOnlyList<CardView> cards)
        {
            for (int player = 0; player < m_seats.Length; player++)
            {
                var hand = m_seats[player];
                var previous = m_previous[player];
                previous.Clear();
                previous.AddRange(hand);
                m_members.Clear();
                for (int i = 0; i < cards.Count; ++i)
                    if (cards[i].Owner == player && cards[i].Zone.Kind == DuelZone.Hand)
                        m_members.Add(cards[i].InstanceId);
                for (int i = hand.Count - 1; i >= 0; --i)
                    if (!m_members.Remove(hand[i])) hand.RemoveAt(i);
                for (int i = 0; i < cards.Count; ++i)
                    if (m_members.Remove(cards[i].InstanceId)) hand.Add(cards[i].InstanceId);
            }
        }
    }
}
