using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AChen.Events;
using AChen.Networking;
using Cysharp.Threading.Tasks;

namespace AChen.Player
{
    /// <summary>
    /// 玩家会话的唯一真相源: 持有令牌与当前玩家资料, 负责登录/恢复/登出, 串行化资料修改与资产操作, 并派发变更事件.
    /// 网络细节交给 AuthApi, 令牌持久化交给 IAuthSessionStore.
    /// </summary>
    public sealed partial class PlayerSession : PersistentMonoSingleton<PlayerSession>
    {
        readonly BackendConfig m_config = new BackendConfig();
        // 资料、资产和卡组写操作共用一把锁，后一个操作取得锁后再读取最新玩家版本。
        readonly SemaphoreSlim m_mutationLock = new(1, 1);
        AuthApi m_api;
        IAuthSessionStore m_sessionStore;
        string m_accessToken;
        string m_refreshToken;

        AuthApi Api => m_api ??= new AuthApi(new BackendHttpClient(m_config));
        IAuthSessionStore SessionStore => m_sessionStore ??= new PlatformAuthSessionStore(m_config);

        public bool IsAuthenticated => !string.IsNullOrEmpty(m_accessToken);
        public AuthUser CurrentUser { get; private set; }
        public PlayerData CurrentPlayer { get; private set; }
        public CardInventoryIndex Inventory { get; private set; }

        /// <summary>每次建立或清理会话都递增; 跨越会话边界的异步操作据此拒绝提交结果.</summary>
        internal long SessionVersion { get; private set; }

        // ---- 会话生命周期 ----

        public async UniTask<AuthUser> RegisterAsync(string username, string password, CancellationToken cancellationToken = default)
        {
            // 发起新认证时就切换会话版本，让先前尚未返回的请求失去提交资格。
            long sessionVersion = ++SessionVersion;
            AuthSession session = await Api.RegisterAsync(username, password, cancellationToken);
            EnsureSessionVersion(sessionVersion);
            CommitSession(session, GameEvent.PlayerRegistered);
            return CurrentUser;
        }

        public async UniTask<AuthUser> LoginAsync(string username, string password, CancellationToken cancellationToken = default)
        {
            long sessionVersion = ++SessionVersion;
            AuthSession session = await Api.LoginAsync(username, password, cancellationToken);
            EnsureSessionVersion(sessionVersion);
            CommitSession(session, GameEvent.PlayerLoggedIn);
            return CurrentUser;
        }

        public async UniTask<bool> TryRestoreSessionAsync(CancellationToken cancellationToken = default)
        {
            if (IsAuthenticated)
            {
                return true;
            }

            // 本地只恢复刷新令牌，访问令牌和玩家资料仍由服务器重新签发与返回。
            if (!SessionStore.TryLoad(out m_refreshToken))
            {
                return false;
            }

            await RefreshAsync(cancellationToken);
            return true;
        }

        public async UniTask RefreshAsync(CancellationToken cancellationToken = default)
        {
            long sessionVersion = SessionVersion;
            if (string.IsNullOrEmpty(m_refreshToken))
            {
                throw new InvalidOperationException("No refresh token is available.");
            }

            try
            {
                AuthSession session = await Api.RefreshAsync(m_refreshToken, cancellationToken);
                EnsureSessionVersion(sessionVersion);
                CommitSession(session, null);
            }
            catch (BackendApiException exception) when (
                exception.StatusCode == 401 && SessionVersion == sessionVersion)
            {
                // 仅清理本次刷新所属的会话，防止旧账号的失败响应退出后来登录的账号。
                ClearSession();
                throw;
            }
        }

        public async UniTask LogoutAsync(CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(m_refreshToken))
            {
                ClearSession();
                return;
            }

            string refreshToken = m_refreshToken;
            long sessionVersion = SessionVersion;
            try
            {
                await Api.LogoutAsync(refreshToken, cancellationToken);
            }
            finally
            {
                // 登出请求等待期间可能已经建立新会话，旧请求不能清掉新登录状态。
                if (SessionVersion == sessionVersion)
                {
                    ClearSession();
                }
            }
        }

        public void ClearSession()
        {
            AuthUser previousUser = CurrentUser;
            PlayerData previousPlayer = CurrentPlayer;
            // 先使在途请求过期，并取消旧账号的活动任务，再清理令牌与玩家资料。
            SessionVersion++;
            m_activities?.Reset();
            m_accessToken = null;
            m_refreshToken = null;
            CurrentUser = null;
            CurrentPlayer = null;
            Inventory = null;
            try
            {
                SessionStore.Clear();
                ALog.Log($"清理玩家会话完成. Player={previousUser?.Id}", ALogCategories.Net);
            }
            finally
            {
                // 即使本地令牌清理抛错，订阅者也需要获知内存中的玩家状态已经清空。
                PlayerChangePublisher.Publish(previousPlayer, null);
                if (previousUser != null)
                {
                    EventCenter.Dispatch(GameEvent.PlayerLoggedOut, previousUser);
                }
            }
        }

        // ---- 玩家资料操作 ----

        public UniTask<PlayerData> RenameAsync(string nickname, CancellationToken cancellationToken = default) =>
            ExecuteMutationAsync("Rename", "Profile", (player, token) =>
            {
                string value = nickname?.Trim() ?? string.Empty;
                if (value.Length is < 2 or > 24 || value.Any(char.IsControl))
                {
                    throw new BackendApiException(422, "VALIDATION_ERROR", "昵称需为 2-24 个字符且不能包含控制字符", localizationKey: "err.nickname_invalid");
                }

                return value == player.Nickname
                    ? UniTask.FromResult(player)
                    : UpdateProfileAsync(value, player.AvatarId, player.BackgroundId, player.AvatarFrameId, player.Revision, token);
            }, cancellationToken);

        public UniTask<PlayerData> SetAvatarAsync(int avatarId, CancellationToken cancellationToken = default) =>
            ExecuteMutationAsync("SetAvatar", avatarId.ToString(), (player, token) =>
            {
                if (!player.OwnedAvatarIds.Contains(avatarId))
                {
                    throw new BackendApiException(422, "AVATAR_NOT_OWNED", "尚未拥有该头像");
                }

                return player.AvatarId == avatarId
                    ? UniTask.FromResult(player)
                    : UpdateProfileAsync(player.Nickname, avatarId, player.BackgroundId, player.AvatarFrameId, player.Revision, token);
            }, cancellationToken);

        public UniTask<PlayerData> SetAvatarFrameAsync(int frameId, CancellationToken cancellationToken = default) =>
            ExecuteMutationAsync("SetAvatarFrame", frameId.ToString(), (player, token) =>
            {
                if (!player.OwnedAvatarFrameIds.Contains(frameId))
                    throw new BackendApiException(422, "AVATAR_FRAME_NOT_OWNED", "尚未拥有该头像框");
                return UpdateProfileAsync(player.Nickname, player.AvatarId, player.BackgroundId, frameId, player.Revision, token);
            }, cancellationToken);

        public UniTask<PlayerData> SetBackgroundAsync(int backgroundId, CancellationToken cancellationToken = default) =>
            ExecuteMutationAsync("SetBackground", backgroundId.ToString(), (player, token) =>
            {
                if (!player.OwnedBackgroundIds.Contains(backgroundId))
                {
                    throw new BackendApiException(422, "WALLPAPER_NOT_OWNED", "尚未拥有该壁纸");
                }

                return UpdateBackgroundAsync(player, backgroundId, token);
            }, cancellationToken);

        public UniTask<PlayerData> SetNextBackgroundAsync(CancellationToken cancellationToken = default) =>
            ExecuteMutationAsync("NextBackground", "Profile", (player, token) =>
            {
                int[] owned = player.OwnedBackgroundIds.OrderBy(value => value).ToArray();
                if (owned.Length == 0)
                {
                    throw new BackendApiException(422, "WALLPAPER_NOT_OWNED", "没有已拥有壁纸", localizationKey: "err.no_owned_wallpaper");
                }

                int index = player.BackgroundId is int id ? Array.IndexOf(owned, id) : -1;
                return UpdateBackgroundAsync(player, owned[(index + 1) % owned.Length], token);
            }, cancellationToken);

        public UniTask<PlayerData> PurchaseShopItemAsync(string catalogType, int itemId, CancellationToken cancellationToken = default) =>
            ExecuteMutationAsync("Purchase", $"{catalogType}/{itemId}", (player, token) =>
                SendAuthenticatedAsync(
                    (accessToken, ct) => Api.PurchaseShopItemAsync(accessToken, catalogType, itemId, player.Revision, ct),
                    token), cancellationToken);

        public UniTask<CardDrawResponse> DrawCardsAsync(int packId, string poolKey, int count, CancellationToken cancellationToken = default) =>
            ExecuteLockedAsync(
                "DrawCards",
                $"{packId}/{poolKey}/{count}",
                (player, token) => SendAuthenticatedDrawAsync(
                    (accessToken, ct) => Api.DrawCardsAsync(accessToken, packId, poolKey, count, player.Revision, ct),
                    token),
                updated => $"Player={updated.Player.Id}; Count={updated.Results.Count}; Revision={updated.Player.Revision}",
                cancellationToken);

        public UniTask<IReadOnlyList<FriendSummaryData>> GetFriendsAsync(
            CancellationToken cancellationToken = default) =>
            SendAuthenticatedCallAsync(Api.GetFriendsAsync, cancellationToken);

        public UniTask<IReadOnlyList<FriendSearchHitData>> SearchFriendsAsync(
            string nickname,
            CancellationToken cancellationToken = default) =>
            SendAuthenticatedCallAsync(
                (accessToken, token) => Api.SearchFriendsAsync(accessToken, nickname, token),
                cancellationToken);

        public UniTask SendFriendRequestAsync(Guid targetPlayerId, CancellationToken cancellationToken = default) =>
            SendAuthenticatedCallAsync(async (accessToken, token) =>
            {
                await Api.SendFriendRequestAsync(accessToken, targetPlayerId, token);
                return true;
            }, cancellationToken);

        public UniTask AcceptFriendRequestAsync(Guid requestId, CancellationToken cancellationToken = default) =>
            SendAuthenticatedCallAsync(async (accessToken, token) =>
            {
                await Api.AcceptFriendRequestAsync(accessToken, requestId, token);
                return true;
            }, cancellationToken);

        public UniTask RejectFriendRequestAsync(Guid requestId, CancellationToken cancellationToken = default) =>
            SendAuthenticatedCallAsync(async (accessToken, token) =>
            {
                await Api.RejectFriendRequestAsync(accessToken, requestId, token);
                return true;
            }, cancellationToken);

        public UniTask<IReadOnlyList<InboxItemData>> GetInboxAsync(
            CancellationToken cancellationToken = default) =>
            SendAuthenticatedCallAsync(Api.GetInboxAsync, cancellationToken);

        public async UniTask<GachaPoolData> GetGachaPoolAsync(string poolKey, CancellationToken cancellationToken = default)
        {
            if (!IsAuthenticated || CurrentPlayer == null)
            {
                throw new BackendApiException(401, "INVALID_ACCESS_TOKEN", "登录状态已失效，请重新登录");
            }

            GachaPoolData pool = await SendAuthenticatedPoolAsync(poolKey, cancellationToken);
            ALog.Log(
                $"读取卡池完成. Pool={pool.PoolKey}; Count={pool.Cards.Count}",
                ALogCategories.Net);
            return pool;
        }

        UniTask<PlayerData> UpdateBackgroundAsync(PlayerData player, int backgroundId, CancellationToken token) =>
            player.BackgroundId == backgroundId
                ? UniTask.FromResult(player)
                : UpdateProfileAsync(player.Nickname, player.AvatarId, backgroundId, player.AvatarFrameId, player.Revision, token);

        UniTask<PlayerData> UpdateProfileAsync(string nickname, int? avatarId, int? backgroundId, int avatarFrameId, long revision, CancellationToken token) =>
            SendAuthenticatedAsync(
                (accessToken, ct) => Api.UpdateProfileAsync(accessToken, nickname, avatarId, backgroundId, avatarFrameId, revision, ct),
                token);

        UniTask<PlayerData> ExecuteMutationAsync(
            string operation,
            string target,
            Func<PlayerData, CancellationToken, UniTask<PlayerData>> execute,
            CancellationToken cancellationToken) =>
            ExecuteLockedAsync(
                operation,
                target,
                execute,
                updated => $"Player={updated.Id}; Revision={updated.Revision}",
                cancellationToken);

        /// <summary>串行执行玩家写操作，并在版本冲突时同步服务器资料；调用方仍负责处理操作失败。</summary>
        async UniTask<T> ExecuteLockedAsync<T>(
            string operation,
            string target,
            Func<PlayerData, CancellationToken, UniTask<T>> execute,
            Func<T, string> successDetail,
            CancellationToken cancellationToken)
        {
            long sessionVersion = SessionVersion;
            await m_mutationLock.WaitAsync(cancellationToken);
            try
            {
                // 排队结束后再取最新资料与版本,并拒绝来自上一会话的操作.
                cancellationToken.ThrowIfCancellationRequested();
                EnsureSessionVersion(sessionVersion);
                PlayerData player = CurrentPlayer;
                if (!IsAuthenticated || player == null)
                {
                    throw new BackendApiException(401, "INVALID_ACCESS_TOKEN", "登录状态已失效，请重新登录");
                }

                T updated = await execute(player, cancellationToken);
                ALog.Log($"玩家操作完成. Operation={operation}; Target={target}; {successDetail(updated)}", ALogCategories.Net);
                return updated;
            }
            catch (BackendApiException exception)
            {
                if (exception.Code == "PLAYER_DATA_CHANGED" && SessionVersion == sessionVersion)
                {
                    // 冲突后同步最新状态,不自动重放购买等有副作用的操作.
                    try
                    {
                        await SendAuthenticatedAsync(Api.GetPlayerAsync, cancellationToken);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception refreshException)
                    {
                        ALog.LogWarning($"冲突后刷新玩家失败. Operation={operation}; Error={refreshException.Message}", ALogCategories.Net);
                    }
                }

                ALog.LogWarning($"玩家操作失败. Operation={operation}; Target={target}; Code={exception.Code}; Status={exception.StatusCode}", ALogCategories.Net);
                throw;
            }
            finally
            {
                m_mutationLock.Release();
            }
        }

        // ---- 鉴权请求与状态提交 ----

        /// <summary>通用鉴权调用：校验响应所属会话，访问令牌过期时刷新并重试一次。</summary>
        async UniTask<T> SendAuthenticatedCallAsync<T>(
            Func<string, CancellationToken, UniTask<T>> call,
            CancellationToken cancellationToken)
        {
            if (!IsAuthenticated)
            {
                throw new BackendApiException(401, "INVALID_ACCESS_TOKEN", "登录状态已失效，请重新登录");
            }

            long sessionVersion = SessionVersion;
            try
            {
                T result = await call(m_accessToken, cancellationToken);
                EnsureSessionVersion(sessionVersion);
                return result;
            }
            catch (BackendApiException exception) when (
                exception.StatusCode == 401 && SessionVersion == sessionVersion &&
                !string.IsNullOrEmpty(m_refreshToken))
            {
                await RefreshAsync(cancellationToken);
                EnsureSessionVersion(sessionVersion);
                T result = await call(m_accessToken, cancellationToken);
                EnsureSessionVersion(sessionVersion);
                return result;
            }
        }

        /// <summary>带访问令牌调用接口; 401 时刷新令牌重试一次, 成功后把返回的玩家资料提交为当前状态.</summary>
        async UniTask<PlayerData> SendAuthenticatedAsync(
            Func<string, CancellationToken, UniTask<PlayerData>> call,
            CancellationToken cancellationToken)
        {
            if (!IsAuthenticated)
            {
                throw new BackendApiException(401, "INVALID_ACCESS_TOKEN", "登录状态已失效，请重新登录");
            }

            long sessionVersion = SessionVersion;
            PlayerData player;
            try
            {
                player = await call(m_accessToken, cancellationToken);
                EnsureSessionVersion(sessionVersion);
            }
            catch (BackendApiException exception) when (
                exception.StatusCode == 401 && SessionVersion == sessionVersion &&
                !string.IsNullOrEmpty(m_refreshToken))
            {
                await RefreshAsync(cancellationToken);
                EnsureSessionVersion(sessionVersion);
                player = await call(m_accessToken, cancellationToken);
                EnsureSessionVersion(sessionVersion);
            }

            SetCurrentPlayer(player);
            return CurrentPlayer;
        }

        async UniTask<GachaPoolData> SendAuthenticatedPoolAsync(string poolKey, CancellationToken cancellationToken)
        {
            if (!IsAuthenticated)
            {
                throw new BackendApiException(401, "INVALID_ACCESS_TOKEN", "登录状态已失效，请重新登录");
            }

            long sessionVersion = SessionVersion;
            try
            {
                GachaPoolData pool = await Api.GetGachaPoolAsync(m_accessToken, poolKey, cancellationToken);
                EnsureSessionVersion(sessionVersion);
                return pool;
            }
            catch (BackendApiException exception) when (
                exception.StatusCode == 401 && SessionVersion == sessionVersion &&
                !string.IsNullOrEmpty(m_refreshToken))
            {
                await RefreshAsync(cancellationToken);
                EnsureSessionVersion(sessionVersion);
                GachaPoolData pool = await Api.GetGachaPoolAsync(m_accessToken, poolKey, cancellationToken);
                EnsureSessionVersion(sessionVersion);
                return pool;
            }
        }

        async UniTask<CardDrawResponse> SendAuthenticatedDrawAsync(
            Func<string, CancellationToken, UniTask<CardDrawResponse>> call,
            CancellationToken cancellationToken)
        {
            if (!IsAuthenticated)
            {
                throw new BackendApiException(401, "INVALID_ACCESS_TOKEN", "登录状态已失效，请重新登录");
            }

            long sessionVersion = SessionVersion;
            CardDrawResponse response;
            try
            {
                response = await call(m_accessToken, cancellationToken);
                EnsureSessionVersion(sessionVersion);
            }
            catch (BackendApiException exception) when (
                exception.StatusCode == 401 && SessionVersion == sessionVersion &&
                !string.IsNullOrEmpty(m_refreshToken))
            {
                await RefreshAsync(cancellationToken);
                EnsureSessionVersion(sessionVersion);
                response = await call(m_accessToken, cancellationToken);
                EnsureSessionVersion(sessionVersion);
            }

            // 抽卡结果用于展示，资产状态以同一响应中的完整玩家资料为准。
            SetCurrentPlayer(response.Player);
            return new CardDrawResponse(response.Results, CurrentPlayer);
        }

        /// <summary>提交服务器返回的会话; evt 为 null 表示令牌刷新, 只更新状态不发登录事件.</summary>
        void CommitSession(AuthSession session, EventId<AuthUser, PlayerData>? evt)
        {
            PlayerData previousPlayer = CurrentPlayer;
            PlayerData player = session.Player;
            // 刷新令牌的响应可能晚于资产操作返回；同一玩家的资料版本不能倒退。
            if (previousPlayer != null && previousPlayer.Id == player.Id && previousPlayer.Revision > player.Revision)
            {
                player = previousPlayer;
            }

            // 先持久化并提交完整会话, 订阅者读取时才能看到一致状态.
            SessionStore.Save(session.RefreshToken);
            m_accessToken = session.AccessToken;
            m_refreshToken = session.RefreshToken;
            CurrentUser = session.User;
            InstallPlayer(previousPlayer, player);
            ALog.Log($"提交玩家会话完成. Event={(evt.HasValue ? evt.Value.Name : "TokenRefreshed")}; Player={session.User.Id}; Revision={player.Revision}", ALogCategories.Net);
            if (evt.HasValue)
            {
                EventCenter.Dispatch(evt.Value, CurrentUser, CurrentPlayer);
            }
        }

        void SetCurrentPlayer(PlayerData player)
        {
            if (CurrentUser == null || player.Id != CurrentUser.Id)
            {
                throw new BackendApiException(401, "SESSION_CHANGED", "登录状态已变更，请重试");
            }

            PlayerData previousPlayer = CurrentPlayer;
            // 并行请求按返回版本决定是否安装，避免较早发出的响应覆盖较新的资产状态。
            if (previousPlayer != null && previousPlayer.Id == player.Id && previousPlayer.Revision > player.Revision)
            {
                return;
            }

            InstallPlayer(previousPlayer, player);
        }

        void InstallPlayer(PlayerData previous, PlayerData player)
        {
            bool changed = PlayerChangePublisher.CardsChanged(previous, player);
            if (previous?.Id != player.Id) Inventory = new CardInventoryIndex(LocalGameConfiguration.DeckRules);
            if (changed) Inventory.Synchronize(player.OwnedCards, player.OwnedArtIds);
            CurrentPlayer = player;
            PlayerChangePublisher.Publish(previous, player, changed);
        }

        void EnsureSessionVersion(long sessionVersion)
        {
            if (SessionVersion != sessionVersion)
            {
                throw new BackendApiException(401, "SESSION_CHANGED", "登录状态已变更，请重试");
            }
        }
    }
}
