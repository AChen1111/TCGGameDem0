using System;
using AChen.Duel.Presentation;
using NUnit.Framework;

public sealed class BattleAppearanceRefreshTests
{
    const string Ash = "14558127";

    [TestCase("14558128", 0)]
    [TestCase(Ash, 1)]
    public void ChangingOneCopyUpdatesItsSurfaceWithoutRepositioningTheHand(string artId, int rarity)
    {
        var definition = new DuelCardSpec(Ash, "Card01", CardKind.Monster, CardFrame.Effect);
        CardView Copy(int id) => new CardView(id, 0, definition, new ZoneRef(DuelZone.Hand, 0),
            CardPosition.FaceUp, false, Array.Empty<ZoneRef>(), Array.Empty<CardPosition>());
        DuelView View(CardView first, CardView second) => new DuelView(
            new[] { first, second }, Array.Empty<ZoneRef>(), 0, 1, DuelPhase.Main1, false,
            PlacementView.Empty, new[] { 180f, 180f }, false, Array.Empty<DuelPhase>());
        var changes = new BattleBoardChanges();
        changes.Reset(View(Copy(1), Copy(2)));
        var changed = Copy(1);
        changed.ArtId = artId;
        changed.Rarity = rarity;
        var untouched = Copy(2);
        var next = View(changed, untouched);
        changes.Compare(next, 0);
        Assert.That(changes.CardChanged(changed), Is.True);
        Assert.That(changes.CardChanged(untouched), Is.False);
        Assert.That(changes.LayoutChanged(changed), Is.False);
        Assert.That(changes.HandsChanged, Is.False);
        changes.Compare(next, 0);
        Assert.That(changes.HasChanges, Is.False);
    }
}
