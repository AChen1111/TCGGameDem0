using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using AChen.Configuration;
using AChen.Networking;
using AChen.Player;
using Cysharp.Threading.Tasks;

namespace AChen.Activities
{
    /// <summary>单个活动的运行时容器；同步时保留容器，只替换它持有的快照。</summary>
    public abstract class Activity : IDisposable
    {
        public ActivitySnapshot Snapshot { get; private set; }
        public void Apply(ActivitySnapshot snapshot) => Snapshot = snapshot;
        public virtual void Dispose() { }
    }
    public sealed class NoticeActivity : Activity { }
    public sealed class GiftActivity : Activity { }
    public sealed class SignInActivity : Activity { }
    public sealed class ExchangeActivity : Activity { }
    public sealed class MilestoneActivity : Activity { }

    /// <summary>用服务端时间加单调计时器的经过时长估算当前时间，避免设备系统时间调整影响活动排期。</summary>
    public sealed class ActivityClock
    {
        DateTimeOffset m_server;
        long m_received;
        public DateTimeOffset Now => m_server.AddSeconds((Stopwatch.GetTimestamp() - m_received) / (double)Stopwatch.Frequency);
        public void Synchronize(DateTimeOffset server) { m_server = server; m_received = Stopwatch.GetTimestamp(); }
    }
    /// <summary>管理当前账号的活动快照、配置准备、领取请求和展示回执，并通知界面刷新。</summary>
    public sealed class ActivityManager
    {
        readonly PlayerSession m_session;
        // 配置刷新与展示回执共用同步锁，读取新状态前先提交尚未确认的展示记录。
        readonly SemaphoreSlim m_sync = new SemaphoreSlim(1, 1);
        // 网络中断时保留领取请求及其 RequestId，让手动重试沿用同一次领取身份。
        readonly Dictionary<string, ActivityClaimRequest> m_requests = new Dictionary<string, ActivityClaimRequest>();
        readonly Dictionary<string, (string id, ActivityPopupShownRequest request)> m_receipts = new Dictionary<string, (string, ActivityPopupShownRequest)>();
        Dictionary<string, Activity> m_items = new Dictionary<string, Activity>();
        ActivityConfiguration m_configuration;
        bool m_watching;
        long m_version = -1;
        CancellationTokenSource m_lifetime = new CancellationTokenSource();
        public readonly ActivityClock Clock = new ActivityClock();
        public ActivityListResponse Snapshot { get; private set; } = new ActivityListResponse();
        public IEnumerable<ActivitySnapshot> Items => m_items.Values.Select(x => x.Snapshot);
        public bool IsReady { get; private set; }
        public bool IsStale { get; private set; } = true;
        public bool IsBusy { get; private set; }
        public bool IsLoading { get; private set; }
        public event Action Changed;
        public ActivityManager(PlayerSession session) { m_session = session; m_configuration = new ActivityConfiguration(session); }

        public void Reset()
        {
            // 换账号时取消下载和定时同步，旧任务不能继续安装属于上一会话的活动状态。
            m_lifetime.Cancel(); m_lifetime.Dispose(); m_lifetime = new CancellationTokenSource();
            m_configuration = new ActivityConfiguration(m_session); m_watching = false; SceneTransitionOverlay.EndActivities();
            foreach (var item in m_items.Values) item.Dispose();
            m_items.Clear(); m_requests.Clear(); m_receipts.Clear(); Snapshot = new ActivityListResponse();
            IsReady = false; IsStale = true; IsBusy = false; IsLoading = false; m_version = m_session.SessionVersion;
            Changed?.Invoke();
        }
        /// <summary>同步活动总表与当前开放的子表；visit 表示本次同步同时记录大厅访问。</summary>
        public UniTask RefreshAsync(bool visit, CancellationToken token) => RefreshAsync(visit, token, true);

        async UniTask RefreshAsync(bool visit, CancellationToken token, bool interactive)
        {
            if (m_version != m_session.SessionVersion) Reset();
            // 调用方退出或整个会话重置，都应终止这次刷新。
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, m_lifetime.Token);
            var ct = linked.Token;
            await m_sync.WaitAsync(ct);
            long version = m_session.SessionVersion;
            IsLoading = true; Changed?.Invoke();
            try
            {
                while (true)
                {
                    try
                    {
                        await FlushReceiptsAsync(ct);
                        var index = await m_session.LoadActivitiesAsync(visit, ct);
                        long received = Stopwatch.GetTimestamp();
                        ct.ThrowIfCancellationRequested();
                        if (version != m_session.SessionVersion) throw new OperationCanceledException();
                        // 首次加载、状态过期或开放活动发生变化时，暂时阻止使用旧配置领取。
                        bool gate = !IsReady || IsStale || m_configuration.RequiresLoading(index);
                        if (gate)
                        {
                            IsStale = true;
                            if (interactive) SceneTransitionOverlay.ActivityProgress("正在准备活动配置", 0);
                            Changed?.Invoke();
                        }
                        var response = await m_configuration.PrepareAsync(index,
                            (text, value) => { if (gate && interactive) SceneTransitionOverlay.ActivityProgress(text, value); }, ct);
                        ct.ThrowIfCancellationRequested();
                        // 把下载耗时补到总表的服务器时间上，再检查排期与日切边界。
                        var preparedTime = index.ServerTime.AddSeconds((Stopwatch.GetTimestamp() - received) / (double)Stopwatch.Frequency);
                        if (index.Activities.Any(x => x.Master.IsOpen(preparedTime) != x.Master.IsOpen(index.ServerTime)) || preparedTime >= index.NextResetAt)
                            continue; // 下载跨过排期或日切边界，重新读取状态后再安装。
                        Install(response); Clock.Synchronize(preparedTime); m_configuration.Commit(index); SceneTransitionOverlay.EndActivities();
                        return;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception error) when (interactive)
                    {
                        IsStale = true; Changed?.Invoke();
                        if (ContentSession.RestartRequired)
                        {
                            SceneTransitionOverlay.EndActivities(); ContentUpdatePrompt.ShowRestart();
                            await UniTask.WaitUntil(() => false, cancellationToken: ct);
                        }
                        await SceneTransitionOverlay.ActivityRetryAsync(error.Message, ct);
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { IsStale = true; Changed?.Invoke(); throw; }
            finally { IsLoading = false; m_sync.Release(); Changed?.Invoke(); }
        }
        // 启动阶段的失败由 SingletonManager 处理，切入大厅后再开始定时刷新。
        internal UniTask PrepareStartupAsync(CancellationToken token) => RefreshAsync(false, token, false);

        public async UniTask WaitUntilReadyAsync(CancellationToken token)
        {
            await RefreshAsync(false, token);
            BeginWatching();
        }

        internal void BeginWatching()
        {
            if (!m_watching) { m_watching = true; WatchAsync(m_lifetime.Token).Forget(); }
        }

        async UniTaskVoid WatchAsync(CancellationToken token)
        {
            try
            {
                float refresh = UnityEngine.Time.realtimeSinceStartup + 60;
                while (true)
                {
                    await UniTask.Delay(250, ignoreTimeScale: true, cancellationToken: token);
                    var now = Clock.Now;
                    // 日常每分钟同步一次；活动开启、关闭或日切时提前刷新，避免继续显示上一周期状态。
                    bool boundary = m_configuration.Index.Activities.Any(x => x.Master.IsOpen(now) != x.Master.IsOpen(m_configuration.Index.ServerTime)) || now >= Snapshot.NextResetAt;
                    if (UnityEngine.Time.realtimeSinceStartup >= refresh || boundary)
                    {
                        if (boundary) { IsStale = true; SceneTransitionOverlay.ActivityProgress("正在更新活动配置", 0); Changed?.Invoke(); }
                        await RefreshAsync(false, token); refresh = UnityEngine.Time.realtimeSinceStartup + 60;
                    }
                }
            }
            catch (OperationCanceledException) { }
        }
        void Install(ActivityListResponse snapshot)
        {
            // 较晚返回的旧快照不能覆盖已经安装的新快照。
            if (IsReady && snapshot.ServerTime < Snapshot.ServerTime) return;
            if (snapshot.SchemaVersion != 2 || snapshot.Activities.Select(x => x.Definition.Id).Distinct().Count() != snapshot.Activities.Count)
                throw new FormatException("活动快照协议无效");
            // 先检查全部活动并建立下一份映射，再统一替换快照，避免逐项安装产生混合状态。
            var next = new Dictionary<string, Activity>();
            foreach (var state in snapshot.Activities)
            {
                var d = state.Definition;
                if (d.NameKey.Length == 0 || d.Entries.Select(x => x.Id).Distinct().Count() != d.Entries.Count)
                    throw new FormatException("活动名称或领取项无效");
                Activity item;
                if (m_items.TryGetValue(d.Id, out var old))
                {
                    if (old.Snapshot.Definition.Type != d.Type) throw new FormatException("同一活动的类型发生变化");
                    item = old;
                }
                else item = d.Type switch
                { ActivityType.Notice => new NoticeActivity(), ActivityType.Gift => new GiftActivity(), ActivityType.SignIn => new SignInActivity(),
                    ActivityType.Exchange => new ExchangeActivity(), ActivityType.Milestone => new MilestoneActivity(), _ => throw new FormatException("未知活动类型") };
                next.Add(d.Id, item);
            }
            foreach (var item in m_items.Where(x => !next.ContainsKey(x.Key))) item.Value.Dispose();
            foreach (var state in snapshot.Activities) next[state.Definition.Id].Apply(state);
            m_items = next; Snapshot = snapshot; Clock.Synchronize(snapshot.ServerTime); IsReady = true; IsStale = false;
            Changed?.Invoke();
        }
        public bool TryGet(string id, out ActivitySnapshot state)
        {
            bool exists = m_items.TryGetValue(id, out var item); state = exists ? item.Snapshot : null; return exists;
        }
        public bool Running(ActivitySnapshot state) => state.Status == "running" && (state.Definition.ScheduleMode == ActivityScheduleMode.Permanent ||
            Clock.Now >= state.Definition.StartsAt && Clock.Now < state.Definition.EndsAt);
        // 配置有效、周期未切换且活动可领取时才放行；待确认的旧请求也允许以相同身份重试。
        public bool CanClaim(ActivitySnapshot state, string entry) => IsReady && !IsStale && !IsBusy && Clock.Now < Snapshot.NextResetAt && !ContentSession.RestartRequired && Running(state) &&
            state.Eligible && (state.PlayerState.EntryStates.Single(x => x.EntryId == entry).CanClaim || HasPendingRequest(state.Definition.Id, entry));
        public bool HasPendingRequest(string id, string entry) => m_requests.ContainsKey(id + "/" + entry);
        public IEnumerable<ActivitySnapshot> PageItems => Items.Where(x => x.Definition.DisplayMode != ActivityDisplayMode.Popup && (x.Eligible || x.Definition.ShowLocked) && (!x.PlayerState.Completed || !x.Definition.HideWhenCompleted))
            .OrderBy(x => x.Definition.SortOrder).ThenBy(x => x.Definition.Id, StringComparer.Ordinal);
        public int ClaimableCount => PageItems.Count(x => x.PlayerState.EntryStates.Any(e => CanClaim(x, e.EntryId)));
        public async UniTask<ActivityClaimResult> ClaimAsync(string id, string entryId, CancellationToken token)
        {
            var state = m_items[id].Snapshot;
            if (!CanClaim(state, entryId)) throw new InvalidOperationException("当前活动不可领取，请刷新");
            string operation = id + "/" + entryId;
            // 首次领取固定配置版本、玩家版本与周期；重试复用这些值，而不是构造新的领取操作。
            if (!m_requests.TryGetValue(operation, out var request))
                m_requests[operation] = request = new ActivityClaimRequest { EntryId = entryId, DefinitionVersion = state.Definition.DefinitionVersion,
                    ExpectedRevision = m_session.CurrentPlayer.Revision, PeriodKey = state.PlayerState.EntryStates.Single(x => x.EntryId == entryId).PeriodKey, RequestId = Guid.NewGuid().ToString("D") };
            IsBusy = true; Changed?.Invoke();
            try
            {
                var response = await m_session.ClaimActivityAsync(id, request, state.Definition.Type == ActivityType.Exchange, token);
                m_requests.Remove(operation);
                // 领取已经成功，后续列表刷新失败只影响展示，不改变这次领取的结算结果。
                try { await RefreshAsync(false, token); }
                catch (OperationCanceledException) { throw; }
                catch (Exception error) { ALog.LogWarning("奖励已领取，活动刷新暂未完成: " + error.Message, ALogCategories.Net); }
                return response;
            }
            catch (BackendApiException exception)
            {
                // 有状态码表示收到后端失败响应；传输超时则结果未知，保留请求供幂等重试。
                if (exception.StatusCode > 0) m_requests.Remove(operation);
                IsStale = true;
                if (exception.Code == "ACTIVITY_VERSION_CHANGED") await RefreshAsync(false, token);
                throw;
            }
            catch { IsStale = true; throw; }
            finally { IsBusy = false; Changed?.Invoke(); }
        }
        public async UniTask ReportShownAsync(string id, ActivityPopupShownRequest request, CancellationToken token)
        {
            // 同一活动、弹窗策略和周期只保留一份回执，发送失败后可在下次刷新前补交。
            m_receipts[id + "/" + request.PolicyVersion + "/" + request.PeriodKey] = (id, request);
            await m_sync.WaitAsync(token);
            try { await FlushReceiptsAsync(token); }
            finally { m_sync.Release(); }
            await RefreshAsync(false, token);
        }
        async UniTask FlushReceiptsAsync(CancellationToken token)
        {
            // 用副本遍历以便成功后移除原记录；活动或周期已失效的回执无需继续重试。
            foreach (var receipt in m_receipts.ToArray())
            {
                try { await m_session.ReportActivityPopupAsync(receipt.Value.id, receipt.Value.request, token); m_receipts.Remove(receipt.Key); }
                catch (OperationCanceledException) { throw; }
                catch (BackendApiException error) when (error.Code is "ACTIVITY_DISABLED" or "ACTIVITY_ENDED" or "ACTIVITY_VERSION_CHANGED" or "PERIOD_CHANGED") { m_receipts.Remove(receipt.Key); }
                catch (Exception error) { ALog.LogWarning("保留活动展示回执，下一次同步重试: " + error.Message, ALogCategories.Net); break; }
            }
        }
    }
}
