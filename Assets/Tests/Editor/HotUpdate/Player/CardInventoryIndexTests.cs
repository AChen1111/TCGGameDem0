using System;
using System.IO;
using System.Linq;
using AChen.Configuration;
using AChen.Networking;
using AChen.Player;
using NUnit.Framework;

public sealed class CardInventoryIndexTests
{
    [Test]
    public void ArtworkAndRarityShareCountsAcrossSnapshotsWithoutRetainingDismantledCards()
    {
        var files = Directory.GetFiles("Assets/GameConfiguration", "*.bytes")
            .ToDictionary(Path.GetFileNameWithoutExtension, File.ReadAllBytes);
        var index = new CardInventoryIndex(DeckRulesConfiguration.Load(files));
        const string original = "14558127", variant = "14558128";
        index.Synchronize(new[] { new OwnedCardData(original, 0, 2), new OwnedCardData(variant, 4, 1) },
            new[] { variant, original });
        Assert.That(index.Get(variant), Is.SameAs(index.Get(original)));
        Assert.That(index.Get(original).Total, Is.EqualTo(3));
        Assert.That(index.GetCount(variant, 4), Is.EqualTo(1));
        Assert.That(index.PreferredArt(original), Is.EqualTo(original));
        index.Synchronize(new[] { new OwnedCardData(original, 4, 1) }, new[] { variant });
        Assert.That(index.Get(original).Total, Is.EqualTo(1));
        Assert.That(index.Get(original).FirstRarity, Is.EqualTo(4));
        Assert.That(index.PreferredArt(original), Is.EqualTo(variant));
        index.Synchronize(Array.Empty<OwnedCardData>(), Array.Empty<string>());
        Assert.That(index.Count, Is.Zero);
        Assert.That(index.Get(variant).Total, Is.Zero);
        Assert.That(index.Get(variant).Arts, Is.Empty);
    }
}
