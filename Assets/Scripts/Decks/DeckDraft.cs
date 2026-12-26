using System;
using System.Collections.Generic;
using System.Linq;
using AChen.Configuration;

namespace AChen.Decks
{
    /// <summary>基于一份已保存卡组创建的可编辑副本；编辑不会直接改动来源快照。</summary>
    public sealed class DeckDraft
    {
        readonly DeckData m_source;
        readonly List<DeckCardEntry> m_main;
        readonly List<DeckCardEntry> m_extra;
        public string Name { get; set; }
        public DeckDraft(DeckData source)
        {
            m_source = source ?? throw new ArgumentNullException(nameof(source));
            Name = source.Name;
            // 复制集合以隔离增删；卡组条目本身通过替换记录更新。
            m_main = source.MainDeck.ToList();
            m_extra = source.ExtraDeck.ToList();
        }
        /// <summary>设置该版本的总张数；0 可移除已下架卡，便于修复旧卡组。保存时统一校验规则。</summary>
        public void SetCardCount(string cardId, int rarity, int count, DeckRulesConfiguration rules)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            DeckSection section = default;
            if (count > 0)
            {
                if (rarity < 0 || rarity > 4) throw new ArgumentOutOfRangeException(nameof(rarity));
                if (rules == null) throw new InvalidOperationException("组卡配置未就绪");
                if (!rules.TryGetSection(cardId, out section)) throw new ArgumentException("未知卡牌: " + cardId, nameof(cardId));
            }
            // 先从两个分区移除同一版本，再按当前规则放回，避免旧分区或重复条目残留。
            // count 为 0 时只做移除，不要求该卡仍存在于当前配置中。
            m_main.RemoveAll(x => x != null && x.CardId == cardId && x.Rarity == rarity);
            m_extra.RemoveAll(x => x != null && x.CardId == cardId && x.Rarity == rarity);
            if (count > 0) (section == DeckSection.Main ? m_main : m_extra).Add(new DeckCardEntry(cardId, rarity, count));
        }

        /// <summary>导出当前内容，并保留来源卡组的版本供服务器检查并发保存冲突。</summary>
        public DeckData ToData() => new DeckData(m_source.Id, Name, m_main, m_extra,
            m_source.Revision, m_source.CreatedAt, m_source.UpdatedAt);
    }
}
