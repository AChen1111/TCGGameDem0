using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    internal static class HeroContinuousRule
    {
        public static IEnumerable<DuelCardState> Monsters(EffectContext context, int player) => context.State.Cards.Where(card =>
            card.Controller == player && (card.Zone == DuelZone.Monster || card.Zone == DuelZone.ExtraMonster)
            && DuelEngine.IsPublic(card));
        public static int AttributeCount(IEnumerable<DuelCardState> monsters) =>
            new[] { 1, 2, 4, 8, 16, 32, 64 }.Count(attribute => monsters.Any(card => (card.CurrentAttribute & attribute) != 0));
    }
}
