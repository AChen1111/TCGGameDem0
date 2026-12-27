using System;
using System.Collections.Generic;
using System.Linq;

namespace AChen.Duel.Core
{
    public interface IActivationCostSelection
    {
        IEnumerable<DuelCardState> CostCandidates(EffectContext context);
        int MinCosts { get; }
        int MaxCosts { get; }
    }

    /// <summary>Cards carries selected activation targets; PayCost records refs and pays no card cost.</summary>
    public interface IActivationSelectedTargets : IActivationCostSelection { }

    public interface IActivationCost : IActivationCostSelection
    {
        bool CanPay(EffectContext context);
        string Validate(EffectContext context, DuelCommand command);
        void Pay(EffectContext context, DuelCommand command, DuelChainLink link);
        int DeckCardsConsumed { get; }
    }

    public sealed class BanishTopCardsCost : IActivationCost
    {
        readonly int m_count;
        public BanishTopCardsCost(int count) { m_count = count; }
        public int MinCosts => 0;
        public int MaxCosts => 0;
        public int DeckCardsConsumed => m_count;
        public IEnumerable<DuelCardState> CostCandidates(EffectContext context) => Array.Empty<DuelCardState>();
        public bool CanPay(EffectContext context) => context.State.Players[context.Player].Deck.Count >= m_count;
        public string Validate(EffectContext context, DuelCommand command) => command.Cards.Length == 0 ? "" : "COST_USES_DECK_TOP";
        public void Pay(EffectContext context, DuelCommand command, DuelChainLink link)
        {
            foreach (var card in context.Deck.Take(m_count).ToArray())
            {
                link.Costs.Add(card.Ref);
                context.MoveAsCost(card, DuelZone.Banished, CardPosition.FaceDown);
            }
        }
    }
}
