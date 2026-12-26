using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using AChen.Configuration;
using AChen.Player;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace AChen.Activities
{
    /// <summary>根据服务端总表准备活动子表，组合配置定义与玩家状态；安装成功后再提交总表基准。</summary>
    public sealed class ActivityConfiguration
    {
        readonly PlayerSession m_session;
        public ActivityIndexResponse Index { get; private set; } = new ActivityIndexResponse();
        public ActivityConfiguration(PlayerSession session) { m_session = session; }
        public static UniTask WaitUntilReadyAsync(CancellationToken token = default) => PlayerSession.Instance.Activities.WaitUntilReadyAsync(token);
        // 比较发布版本和开放活动集合；玩家领取状态变化本身不作为配置变更。
        public bool RequiresLoading(ActivityIndexResponse next) => Index.ReleaseId != next.ReleaseId ||
            !Active(Index, Index.ServerTime).SequenceEqual(Active(next, next.ServerTime));
        static IEnumerable<string> Active(ActivityIndexResponse index, DateTimeOffset now) => index.Activities
            .Where(x => x.Master.IsOpen(now)).Select(x => x.Master.ActivityId).OrderBy(x => x, StringComparer.Ordinal);
        public async UniTask<ActivityListResponse> PrepareAsync(ActivityIndexResponse index, Action<string, float> progress, CancellationToken token)
        {
            if (index.SchemaVersion != 2 || index.Activities.Select(x => x.Master.ActivityId).Distinct().Count() != index.Activities.Count)
                throw new FormatException("活动总表协议无效，须使用版本 2");
            // 缓存的身份同时包括后端地址和服务端刚确认的文件哈希。
            string backend = ActivityCsvConfiguration.Hash(Encoding.UTF8.GetBytes(m_session.ActivityBackendAddress));
            string root = Path.Combine(Application.persistentDataPath, "ActivityConfiguration", backend);
            Directory.CreateDirectory(root);
            // 只为总表时间点已开放的活动准备子表，最终是否跨越排期由 ActivityManager 再检查。
            var opened = index.Activities.Where(x => x.Master.IsOpen(index.ServerTime)).ToArray();
            var snapshot = new ActivityListResponse { DefinitionsRevision = index.DefinitionsRevision, PlayerStateRevision = index.PlayerStateRevision,
                ServerTime = index.ServerTime, ServerDay = index.ServerDay, NextResetAt = index.NextResetAt };
            for (int i = 0; i < opened.Length; i++)
            {
                var item = opened[i];
                var file = index.Files.Single(x => x.Table == item.Master.DetailTable);
                if (file.Sha256.Length != 64 || !System.Text.RegularExpressions.Regex.IsMatch(file.Sha256, "^[0-9a-f]{64}$") ||
                    file.Url != "/api/activities/files/" + index.ReleaseId + "/" + file.Table + ".bytes") throw new FormatException(file.Table + ": 子表下载信息无效");
                progress("正在准备活动 " + item.Master.ActivityId, i / (float)opened.Length);
                string path = Path.Combine(root, file.Sha256 + ".bytes");
                // 命中缓存也必须检查大小和哈希，不能仅凭文件存在就接受旧文件或不完整文件。
                byte[] bytes = File.Exists(path) ? File.ReadAllBytes(path) : await m_session.DownloadActivityAsync(file.Url, token);
                if (bytes.LongLength != file.Size || ActivityCsvConfiguration.Hash(bytes) != file.Sha256)
                { if (File.Exists(path)) File.Delete(path); throw new FormatException(file.Table + ".bytes: 文件大小或 SHA-256 不匹配，请重试"); }
                var d = ActivityCsvConfiguration.Detail(item.Master, bytes, item.DefinitionVersion);
                token.ThrowIfCancellationRequested();
                if (!File.Exists(path)) File.WriteAllBytes(path, bytes);
                // 子表提供活动定义；可见性、资格与领取进度使用本次总表返回的服务器状态。
                d.Popup.ShouldShow = item.ShouldShow;
                snapshot.Activities.Add(new ActivitySnapshot { Definition = d, Status = item.Status, Eligible = item.Eligible,
                    LockedReasonCode = item.LockedReasonCode, LockedCondition = item.LockedCondition, PlayerState = item.PlayerState });
            }
            progress("活动配置已准备", 1);
            return snapshot;
        }
        /// <summary>仅在活动快照安装后更新基准，准备中断时仍保留上一份已生效的总表。</summary>
        public void Commit(ActivityIndexResponse index) => Index = index;
    }
}
