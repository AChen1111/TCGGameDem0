using System;
using System.Collections.Generic;
using System.Linq;
using AChen.Configuration;

/// <summary>每次安装配置时确定卡序与图源，仅在切换语言时重建搜索文字。</summary>
public sealed class CardNameSearch
{
    readonly Dictionary<string, string> m_names = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> m_sources = new(StringComparer.Ordinal);
    public IReadOnlyList<AllCardEntry> Ordered { get; }

    public CardNameSearch(PublishedGameConfig data)
    {
        Ordered = Array.AsReadOnly(data.AllCards.OrderBy(c => c.CardId, StringComparer.Ordinal).ToArray());
        foreach (var card in Ordered) m_sources.Add(card.CardId, card.SourcePool);
        foreach (var art in data.ArtVariants) m_sources.Add(art.ArtId, art.SourcePool);
        RefreshLanguage();
    }

    public void RefreshLanguage()
    {
        foreach (var card in Ordered) m_names[card.CardId] = LocalizationService.GetText("card." + card.CardId + ".name");
    }

    public string SourcePool(string artId) => m_sources[artId];
    public bool Matches(string cardId, string term) => term.Length == 0
        || cardId.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0
        || m_names[cardId].IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
}
