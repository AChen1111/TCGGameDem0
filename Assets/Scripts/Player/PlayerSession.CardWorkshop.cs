using System;
using System.Threading;
using AChen.Networking;
using Cysharp.Threading.Tasks;

namespace AChen.Player
{
    public sealed partial class PlayerSession
    {
        /// <summary>合成与其他资产操作串行执行，成功后提交服务器返回的玩家资料。</summary>
        public UniTask<CardWorkshopResult> CraftCardAsync(string cardId, long expectedUrAmount, CancellationToken ct = default) =>
            ExecuteLockedAsync("CraftCard", cardId, async (player, token) =>
            {
                var result = await SendAuthenticatedCallAsync((access, retry) =>
                    Api.CraftCardAsync(access, cardId, player.Revision, expectedUrAmount, retry), token);
                SetCurrentPlayer(result.Player);
                return result;
            }, result => $"Revision={result.Player.Revision}; UR={result.Player.Ur}", ct);

        /// <summary>按卡牌、稀有度和数量拆解；UR 与收藏数量统一取服务端结算后的值。</summary>
        public UniTask<CardWorkshopResult> DismantleCardAsync(string cardId, int rarity, int count, long expectedUrAmount, CancellationToken ct = default) =>
            ExecuteLockedAsync("DismantleCard", cardId, async (player, token) =>
            {
                var result = await SendAuthenticatedCallAsync((access, retry) =>
                    Api.DismantleCardAsync(access, cardId, rarity, count, player.Revision, expectedUrAmount, retry), token);
                SetCurrentPlayer(result.Player);
                return result;
            }, result => $"Revision={result.Player.Revision}; UR={result.Player.Ur}", ct);

        /// <summary>领取指定礼品，并通过统一的玩家资料提交入口通知资产变更。</summary>
        public UniTask<GiftClaimResult> ClaimGiftAsync(Guid giftId, CancellationToken ct = default) =>
            ExecuteLockedAsync("ClaimGift", giftId.ToString("D"), async (player, token) =>
            {
                var result = await SendAuthenticatedCallAsync((access, retry) =>
                    Api.ClaimGiftAsync(access, giftId, player.Revision, retry), token);
                SetCurrentPlayer(result.Player);
                return result;
            }, result => $"Revision={result.Player.Revision}; UR={result.Player.Ur}", ct);
    }
}
