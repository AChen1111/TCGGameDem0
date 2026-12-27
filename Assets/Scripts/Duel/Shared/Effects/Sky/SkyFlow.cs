using System.Linq;

namespace AChen.Duel.Core
{
    internal static class SkyFlow
    {
        internal static int GraveSpells(EffectContext context) => context.State.Cards.Count(c =>
            c.Owner == context.Player && c.Zone == DuelZone.Graveyard && context.Catalog.Get(c.DefinitionId).Kind == RuleCardKind.Spell);
    }
}
