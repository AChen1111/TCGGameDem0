using System;
using System.Collections.Generic;
using System.Linq;
using AChen.Configuration;

namespace AChen.Decks
{
    /// <summary>编辑草稿与已保存快照；失败的增减不会修改草稿。</summary>
    public sealed class DeckEditorState
    {
        DeckData m_saved;
        public DeckDraft Draft { get; private set; }
        public DeckEditorState(DeckData saved) { AcceptSaved(saved); }
        /// <summary>以服务器返回的保存结果重建草稿，同时更新未保存变更的比较基准。</summary>
        public void AcceptSaved(DeckData saved) { m_saved = saved; Draft = new DeckDraft(saved); }
        public bool IsDirty => Draft.Name != m_saved.Name || !Same(Draft.ToData().MainDeck, m_saved.MainDeck)
            || !Same(Draft.ToData().ExtraDeck, m_saved.ExtraDeck);
        // 卡组内容按卡牌与稀有度比较，忽略列表顺序，避免仅排序变化就标记为未保存。
        static bool Same(IReadOnlyList<DeckCardEntry> a, IReadOnlyList<DeckCardEntry> b) =>
            a.OrderBy(x => x.CardId, StringComparer.Ordinal).ThenBy(x => x.Rarity)
                .Select(x => (x.CardId, x.Rarity, x.Count)).SequenceEqual(
                    b.OrderBy(x => x.CardId, StringComparer.Ordinal).ThenBy(x => x.Rarity).Select(x => (x.CardId, x.Rarity, x.Count)));
        public int Count(string id, int rarity) => Draft.ToData().MainDeck.Concat(Draft.ToData().ExtraDeck)
            .Where(x => x.CardId == id && x.Rarity == rarity).Sum(x => x.Count);
        public DeckValidationResult TryChange(string id, int rarity, int delta,
            DeckRulesConfiguration rules, IReadOnlyList<DeckCardEntry> inventory)
        {
            int count = Count(id, rarity) + delta;
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(delta));
            // 先在临时草稿上修改并检查，只有合法结果才替换当前草稿。
            // 草稿模式允许卡组尚未达到上场张数，仍限制持有数量、分区和同名卡上限。
            var next = new DeckDraft(Draft.ToData());
            next.SetCardCount(id, rarity, count, rules);
            var result = DeckValidator.Validate(next.ToData(), rules, inventory, DeckValidationMode.Draft);
            if (result.IsValid) Draft = next;
            return result;
        }
    }
}
