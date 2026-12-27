using System;
using System.IO;
using System.Linq;
using AChen.Configuration;
using AChen.Decks;
using AChen.Networking;
using AChen.Player;
using NUnit.Framework;

public sealed class DeckAppearanceInventoryTests
{
    const string Ash = "14558127";
    const string Alternate = "14558128";
    DeckRulesConfiguration m_rules;
    CardInventoryIndex m_inventory;

    [SetUp]
    public void LoadPackagedRules()
    {
        var files = Directory.GetFiles("Assets/GameConfiguration", "*.bytes")
            .ToDictionary(Path.GetFileNameWithoutExtension, File.ReadAllBytes);
        m_rules = DeckRulesConfiguration.Load(files);
        m_inventory = new CardInventoryIndex(m_rules);
        m_inventory.Synchronize(new[] { new OwnedCardData(Ash, 0, 1), new OwnedCardData(Ash, 1, 2) },
            new[] { Ash, Alternate });
    }

    static DeckData Deck(params DeckCardEntry[] cards) =>
        new DeckData(Guid.NewGuid(), "双画", cards, Array.Empty<DeckCardEntry>(), 1);

    [Test]
    public void OneCopyOfEachFinishAllowsTwoArtworksWithoutDuplicatingStockOrTheCopyLimit()
    {
        var state = new DeckEditorState(Deck(new DeckCardEntry(Ash, 0, 1, Ash)));
        var insufficient = state.TryChange(Ash, 0, 1, m_rules, m_inventory, Alternate);
        Assert.That(insufficient.Issues.Single().Code, Is.EqualTo(DeckIssueCode.NotOwned));
        Assert.That(state.IsDirty, Is.False);
        Assert.That(state.TryChange(Ash, 1, 1, m_rules, m_inventory, Alternate).IsValid, Is.True);
        var overLimit = state.TryChange(Ash, 1, 1, m_rules, m_inventory, Ash);
        Assert.That(overLimit.Issues.Single().Code, Is.EqualTo(DeckIssueCode.CopyLimitExceeded));
        var saved = DeckValidator.PrepareSave(state.Draft.ToData(), m_rules, m_inventory);
        Assert.That(saved.MainDeck.Count, Is.EqualTo(2));
        Assert.That(saved.MainDeck.Single(c => c.Rarity == 1).ArtId, Is.EqualTo(Alternate));
        Assert.That(m_inventory.GetCount(Alternate, 1), Is.EqualTo(2));
    }

    [Test]
    public void TwoCopiesWithSameFinishRemainIndependentlyEditableAfterSaving()
    {
        var saved = DeckValidator.PrepareSave(Deck(
            new DeckCardEntry(Ash, 1, 1, Alternate), new DeckCardEntry(Ash, 1, 1, Ash)), m_rules, m_inventory);
        var state = new DeckEditorState(saved);
        Assert.That(state.Count(Ash, 1), Is.EqualTo(2));
        Assert.That(state.Count(Ash, 1, Alternate), Is.EqualTo(1));
        Assert.That(state.TryChange(Ash, 1, -1, m_rules, m_inventory, Alternate).IsValid, Is.True);
        Assert.That(state.Draft.ToData().MainDeck.Single().ArtId, Is.EqualTo(Ash));
        Assert.That(state.TryChange(Ash, 1, 1, m_rules, m_inventory, Ash).IsValid, Is.True);
        Assert.That(state.IsDirty, Is.True);
        Assert.That(state.Count(Ash, 1, Ash), Is.EqualTo(2));
        Assert.That(state.TryReplace(Ash, 1, Ash, 1, Alternate, m_rules, m_inventory).IsValid, Is.True);
        Assert.That(state.IsDirty, Is.False);
        var unavailable = state.TryReplace(Ash, 1, Ash, 3, Alternate, m_rules, m_inventory);
        Assert.That(unavailable.Issues.Single().Code, Is.EqualTo(DeckIssueCode.NotOwned));
        Assert.That(state.IsDirty, Is.False);
        Assert.That(state.Count(Ash, 1, Ash), Is.EqualTo(1));
    }
}
