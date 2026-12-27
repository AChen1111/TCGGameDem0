using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AChen.Configuration;
using AChen.Decks;
using AChen.Networking;

namespace AChen.Player
{
    /// <summary>同步服务端整份收藏快照，只替换变动的数量。卡图独立于稀有度，不重复计算持有量。</summary>
    public sealed class CardInventoryIndex : IDeckInventory
    {
        public sealed class Holding
        {
            readonly int[] m_counts = new int[5];
            readonly List<string> m_arts = new();
            public int Total { get; private set; }
            public IReadOnlyList<int> Counts { get; }
            public IReadOnlyList<string> Arts { get; }
            public int FirstRarity => Array.FindIndex(m_counts, count => count > 0);
            public Holding()
            {
                Counts = Array.AsReadOnly(m_counts);
                Arts = m_arts.AsReadOnly();
            }
            internal void Set(int rarity, int count)
            {
                Total += count - m_counts[rarity];
                m_counts[rarity] = count;
            }
            internal void ResetArts() => m_arts.Clear();
            internal void AddArt(string id) => m_arts.Add(id);
        }

        static readonly Holding Empty = new();
        readonly Dictionary<string, Holding> m_cards = new(StringComparer.Ordinal);
        readonly Dictionary<(string Id, int Rarity), int> m_incoming = new();
        readonly List<DeckCardEntry> m_entries = new();
        readonly DeckRulesConfiguration m_rules;

        public CardInventoryIndex(DeckRulesConfiguration rules) => m_rules = rules;
        public Holding Get(string id) => m_cards.TryGetValue(m_rules.ResolveCardId(id), out var stock) ? stock : Empty;
        public int GetCount(string id, int rarity) => Get(id).Counts[rarity];
        public bool HasArt(string id, string artId) => Get(id).Arts.Contains(artId);
        public string PreferredArt(string id)
        {
            var arts = Get(id).Arts;
            return arts.Count == 0 || arts.Contains(id) ? id : arts[0];
        }

        Holding Track(string cardId)
        {
            if (!m_cards.TryGetValue(cardId, out var stock)) m_cards.Add(cardId, stock = new Holding());
            return stock;
        }

        public void Synchronize(IReadOnlyList<OwnedCardData> cards, IReadOnlyList<string> artIds)
        {
            m_incoming.Clear();
            for (int i = 0; i < cards.Count; i++)
            {
                var item = cards[i];
                var key = (m_rules.ResolveCardId(item.CardId), item.Rarity);
                m_incoming.TryGetValue(key, out int count);
                m_incoming[key] = checked(count + item.Count);
            }
            // 删掉已分解的版本，复用未发生变化的条目。每个快照只扫描一次库存。
            int write = 0;
            for (int i = 0; i < m_entries.Count; i++)
            {
                var item = m_entries[i];
                var key = (item.CardId, item.Rarity);
                m_incoming.TryGetValue(key, out int count);
                m_incoming.Remove(key);
                if (item.Count != count) m_cards[item.CardId].Set(item.Rarity, count);
                if (count > 0) m_entries[write++] = count == item.Count ? item : new DeckCardEntry(item.CardId, item.Rarity, count);
            }
            m_entries.RemoveRange(write, m_entries.Count - write);
            foreach (var pair in m_incoming)
            {
                if (pair.Value <= 0) continue;
                Track(pair.Key.Id).Set(pair.Key.Rarity, pair.Value);
                m_entries.Add(new DeckCardEntry(pair.Key.Id, pair.Key.Rarity, pair.Value));
            }
            foreach (var stock in m_cards.Values) stock.ResetArts();
            for (int i = 0; i < artIds.Count; i++)
                Track(m_rules.ResolveCardId(artIds[i])).AddArt(artIds[i]);
        }

        public int Count => m_entries.Count;
        public DeckCardEntry this[int index] => m_entries[index];
        public IEnumerator<DeckCardEntry> GetEnumerator() => m_entries.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
