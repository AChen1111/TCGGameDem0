using System.Linq;
using AChen.Duel.Client;
using AChen.Duel.ClientTesting;
using AChen.Duel.Core;
using NUnit.Framework;
using UnityEngine;

public sealed class DuelDebugScenarioTests
{
    [TestCase(CardPosition.FaceDownDefense)]
    [TestCase(CardPosition.FaceUpAttack)]
    public void ThisTurnNormalSummonConsumesTheSeatAllowanceEvenAfterTheMonsterLeaves(CardPosition position)
    {
        var scene = new DuelDebugScenario();
        var summoned = scene.Add("37351133", 0, DuelZone.Monster);
        summoned.ThisTurn = true;
        summoned.Position = position;
        scene.Add("37351133", 0, DuelZone.Hand);
        var engine = scene.CreateEngine();
        Assert.That(engine.State.Players[0].NormalSummonsThisTurn, Is.EqualTo(1));
        Assert.That(engine.State.Players[1].NormalSummonsThisTurn, Is.Zero);
        Assert.That(engine.QueryLegalActions(0).Any(a => a.Kind == DuelCommandKind.NormalSummon), Is.False);
        var draft = DuelDebugScenario.Capture(engine.State);
        draft.Cards.RemoveAll(c => c.Zone == DuelZone.Monster);
        var saved = JsonUtility.FromJson<DuelDebugScenario>(JsonUtility.ToJson(draft));
        Assert.That(saved.CreateEngine().State.Players[0].NormalSummonsThisTurn, Is.EqualTo(1));
        saved.P1Normal = DuelDebugScenario.NormalSummonUse.Available;
        Assert.That(saved.CreateEngine().QueryLegalActions(0).Any(a => a.Kind == DuelCommandKind.NormalSummon), Is.True);
    }

    [Test]
    public void EarlierSpecialSummonIsATargetAndKeepsItsTurnWhenCaptured()
    {
        var scene = new DuelDebugScenario { Turn = 5 };
        scene.Add("33698022", 0, DuelZone.Monster);
        scene.Add("66011101", 1, DuelZone.Monster);
        var engine = scene.CreateEngine();
        var dragon = engine.State.Cards.Single(c => c.Controller == 0);
        var target = engine.State.Cards.Single(c => c.Controller == 1);
        Assert.That(target.SummonedTurn, Is.EqualTo(4));
        var effect = (IActivationTargetSelection)engine.Abilities.Get("33698022.1");
        Assert.That(effect.TargetCandidates(new EffectContext(engine, 0, dragon.InstanceId)), Does.Contain(target));
        target.SummonedTurn = 2;
        var restored = DuelDebugScenario.Capture(engine.State).CreateEngine();
        Assert.That(restored.State.Cards.Single(c => c.Controller == 1).SummonedTurn, Is.EqualTo(2));
    }

    [Test]
    public void ExampleSummonOpensSolemnWindowAndRespectsSetTurn()
    {
        var scenario = DuelDebugScenario.Example();
        var engine = scenario.CreateEngine();
        var summon = engine.QueryLegalActions(0).Single(a => a.Kind == DuelCommandKind.SpecialSummon);
        var trap = engine.State.Cards.Single(c => c.DefinitionId == "41420027");
        var ability = engine.Abilities.Get("41420027.1");
        Assert.That(DuelDebugScenario.Explain(engine, trap, ability), Does.Contain("召唤"));
        var result = engine.Apply(new DuelCommand { Kind = DuelCommandKind.SpecialSummon, Player = 0,
            CardId = summon.Card.InstanceId, Cards = summon.SelectionCards.Select(c => c.InstanceId).ToArray(),
            Slot = summon.Slots[0], Position = CardPosition.FaceUpAttack });
        Assert.That(result.Accepted, Is.True, result.Error);
        Assert.That(engine.State.WaitingSeat, Is.EqualTo(1));
        Assert.That(DuelDebugScenario.Explain(engine, trap, ability), Is.Empty);
        Assert.That(engine.QueryLegalActions(1).Any(a => a.AbilityId == ability.AbilityId), Is.True);
        trap.SetTurn = engine.State.Turn;
        Assert.That(DuelDebugScenario.Explain(engine, trap, ability), Does.Contain("刚盖放"));
        Assert.That(engine.QueryLegalActions(1).Any(a => a.AbilityId == ability.AbilityId), Is.False);
    }

    [Test]
    public void RestoredSceneRebuildsHostLinksAndPreservesDeckOrderWithoutMovementEvents()
    {
        var scene = new DuelDebugScenario { Turn = 8, TurnPlayer = 1, Life = new[] { 1000, 2500 } };
        var host = scene.Add("66011101", 1, DuelZone.ExtraMonster, 1);
        scene.Add("37351133", 1, DuelZone.Material, host: host.Key);
        scene.Add("37351133", 0, DuelZone.Material, host: host.Key);
        scene.Add("49299410", 1, DuelZone.Deck);
        scene.Add("37351133", 1, DuelZone.Deck);
        scene.Add("41420027", 0, DuelZone.Hand);
        scene.Add("37351133", 1, DuelZone.Graveyard);
        scene.Add("49299410", 0, DuelZone.Banished);
        var engine = scene.CreateEngine();
        var text = JsonUtility.ToJson(DuelDebugScenario.Capture(engine.State));
        var copy = JsonUtility.FromJson<DuelDebugScenario>(text).CreateEngine();
        var state = copy.State;
        Assert.That(state.Turn, Is.EqualTo(8));
        Assert.That(state.TurnPlayer, Is.EqualTo(1));
        Assert.That(state.Players[1].LifePoints, Is.EqualTo(2500));
        CollectionAssert.AreEqual(new[] { "49299410", "37351133" },
            state.Players[1].Deck.Select(id => state.Cards.Single(c => c.InstanceId == id).DefinitionId));
        var xyz = state.Cards.Single(c => c.Zone == DuelZone.ExtraMonster);
        CollectionAssert.AreEquivalent(xyz.Materials, state.Cards.Where(c => c.HostInstanceId == xyz.InstanceId).Select(c => c.InstanceId));
        Assert.That(xyz.Materials, Has.Count.EqualTo(2));
        Assert.That(copy.QueryLegalActions(1).Any(a => a.AbilityId == "66011101.1"), Is.True);
        Assert.That(state.TurnFacts, Is.Empty);
        Assert.That(state.PendingFacts, Is.Empty);
    }

    [Test]
    public void TwoReplaySeatsUseLocalHandlesWithoutDuplicatingPublicCards()
    {
        DuelSeatDto Seat(int seat) => new DuelSeatDto
        {
            Seat = seat, Turn = 2, TurnPlayer = 0, Phase = DuelPhase.Main1,
            MainDeckDefinitions = new[] { "37351133" },
            Players = new[] { new DuelPlayerSnapshotDto { LifePoints = 8000 }, new DuelPlayerSnapshotDto { LifePoints = 4000 } },
            Cards = new[]
            {
                new DuelCardDto { ViewCardId = "host" + seat, DefinitionId = "66011101", Zone = DuelZone.Monster,
                    Position = CardPosition.FaceUpAttack, Controller = 0, Owner = 0 },
                new DuelCardDto { ViewCardId = "mat" + seat, DefinitionId = "37351133", Zone = DuelZone.Material,
                    Position = CardPosition.FaceUp, Controller = 1, Owner = 1, HostViewCardId = "host" + seat },
                new DuelCardDto { ViewCardId = "hand" + seat, DefinitionId = "41420027", Zone = DuelZone.Hand,
                    Position = CardPosition.FaceDown, Controller = seat, Owner = seat }
            }
        };
        var draft = DuelDebugScenario.Capture(Seat(0), Seat(1));
        var state = draft.CreateEngine().State;
        Assert.That(state.Cards.Count, Is.EqualTo(6));
        Assert.That(state.Cards.Single(c => c.Zone == DuelZone.Material).HostInstanceId,
            Is.EqualTo(state.Cards.Single(c => c.Zone == DuelZone.Monster).InstanceId));
    }

    [Test]
    public void DuplicateSharedSlotAndOrphanMaterialsCannotStart()
    {
        var scene = new DuelDebugScenario();
        scene.Add("66011101", 0, DuelZone.ExtraMonster);
        scene.Add("66011101", 1, DuelZone.ExtraMonster);
        Assert.That(scene.Validate(), Does.Contain("已有卡片"));
        scene.Cards[1].Slot = 1;
        scene.Add("37351133", 0, DuelZone.Material, host: 99);
        Assert.That(scene.Validate(), Does.Contain("宿主"));
    }
}
