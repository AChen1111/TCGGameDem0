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
        // 每张画和材质都参与保存与比较，纯排序变化不算修改。
        static bool Same(IReadOnlyList<DeckCardEntry> a, IReadOnlyList<DeckCardEntry> b) =>
            Contents(a).SequenceEqual(Contents(b));
        static IEnumerable<(string, int, string, int)> Contents(IReadOnlyList<DeckCardEntry> entries) =>
            entries.OrderBy(x => x.CardId, StringComparer.Ordinal).ThenBy(x => x.Rarity)
                .ThenBy(x => x.ArtId, StringComparer.Ordinal).Select(x => (x.CardId, x.Rarity, x.ArtId, x.Count));
        public int Count(string id, int rarity, string artId = null)
        {
            var deck = Draft.ToData();
            return deck.MainDeck.Concat(deck.ExtraDeck).Where(x => x.CardId == id && x.Rarity == rarity
                && (artId == null || x.ArtId == artId)).Sum(x => x.Count);
        }
        public DeckValidationResult TryChange(string id, int rarity, int delta,
            DeckRulesConfiguration rules, IReadOnlyList<DeckCardEntry> inventory, string artId = null)
        {
            artId ??= id;
            id = rules.ResolveCardId(id);
            int count = Count(id, rarity, artId) + delta;
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(delta));
            var next = new DeckDraft(Draft.ToData());
            next.SetCardCount(id, rarity, count, rules, artId);
            return Apply(next, rules, inventory);
        }

        /// <summary>将一张已入组的卡替换为指定外观。只校验最终数量，在禁限和库存已满时也能换画。</summary>
        public DeckValidationResult TryReplace(string id, int oldRarity, string oldArt, int newRarity, string newArt,
            DeckRulesConfiguration rules, IReadOnlyList<DeckCardEntry> inventory)
        {
            var next = new DeckDraft(Draft.ToData());
            if (oldRarity != newRarity || oldArt != newArt)
            {
                next.SetCardCount(id, oldRarity, Count(id, oldRarity, oldArt) - 1, rules, oldArt);
                next.SetCardCount(id, newRarity, Count(id, newRarity, newArt) + 1, rules, newArt);
            }
            return Apply(next, rules, inventory);
        }
        DeckValidationResult Apply(DeckDraft next, DeckRulesConfiguration rules, IReadOnlyList<DeckCardEntry> inventory)
        {
            var result = DeckValidator.Validate(next.ToData(), rules, inventory, DeckValidationMode.Draft);
            if (result.IsValid) Draft = next;
            return result;
        }
    }
}
