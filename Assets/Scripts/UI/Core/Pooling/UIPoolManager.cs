using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>一个 UIFrame 内共享名额。只在借出数由 0 变 1、由 1 变 0 时更新轮次与空闲时间。</summary>
public sealed class UIPoolManager
{
    readonly Dictionary<string, UsageRecord> m_records = new(StringComparer.Ordinal);
    readonly Dictionary<string, UITrimPolicy> m_rules = new(StringComparer.Ordinal);
    readonly List<string> m_expired = new();
    readonly Transform m_storage;
    readonly Func<double> m_clock;
    readonly UITrimPolicy m_defaults;
    long m_returnSequence;
    public int MaxPools { get; }
    public int HistoryLimit { get; }
    public int ResidentCount { get; private set; }
    public int RecordCount => m_records.Count;
    public int TotalCreated { get; private set; }
    public int TotalReused { get; private set; }
    public double Now => m_clock();

    public UIPoolManager(UIPoolSettings settings, Transform storage, Func<double> clock)
    {
        settings.Validate();
        m_storage = storage;
        m_clock = clock;
        MaxPools = settings.maxPools;
        HistoryLimit = settings.historyLimit;
        m_defaults = settings.defaults;
        foreach (var rule in settings.rules)
        {
            m_rules.Add(rule.key, rule.policy);
            if (rule.policy.mode != UIPoolMode.Pinned) continue;
            var record = new UsageRecord(rule.key, rule.policy);
            m_records.Add(rule.key, record);
            Register(record);
        }
    }

    public UIPoolLease<T> Rent<T>(T prefab, Transform parent) where T : MonoBehaviour, IUIPoolItem
    {
        string key = prefab.name;
        double now = Now;
        if (!m_records.TryGetValue(key, out var record) || record.Active == 0)
        {
            Sweep(now);
            if (!m_records.TryGetValue(key, out record))
            {
                record = new UsageRecord(key, m_rules.TryGetValue(key, out var policy) ? policy : m_defaults);
                m_records.Add(key, record);
            }
            record.BeginRound(now);
            Admit(record);
        }

        T item;
        if (record.Pool != null && record.Pool.TryTake(out var cached))
        {
            item = (T)cached;
            record.Reused++;
            TotalReused++;
        }
        else
        {
            // 先在停用的节点下创建，完成换父级后才触发 OnEnable。
            item = Object.Instantiate(prefab, m_storage, false);
            item.gameObject.SetActive(false);
            record.Created++;
            TotalCreated++;
        }
#if UNITY_EDITOR
        record.BorrowedIds.Add(item.gameObject.GetEntityId());
#endif
        record.Active++;
        record.Peak = Math.Max(record.Peak, record.Active);
        item.transform.SetParent(parent, false);
        item.gameObject.SetActive(true);
        if (record.Active == 1) Trace(record, "开始借用");
        return new UIPoolLease<T>(this, record, item);
    }

    internal void Release<T>(UsageRecord record, T item) where T : MonoBehaviour, IUIPoolItem
    {
#if UNITY_EDITOR
        record.BorrowedIds.Remove(item.gameObject.GetEntityId());
#endif
        item.gameObject.SetActive(false);
        item.ResetForPool();
        if (record.Pool == null || !record.Pool.TryStore(item, record.IdleLimit, m_storage))
            UIObjectPool.Discard(item);
        record.Active--;
        if (record.Active > 0) return;
        record.EndRound(Now, ++m_returnSequence);
        Trace(record, "全部归还");
        if (record.Pool == null) LimitHistory();
    }

    void Register(UsageRecord record)
    {
        record.Pool = new UIObjectPool();
        ResidentCount++;
        Trace(record, record.State == UIPoolState.Pinned ? "预留" : "入池");
    }

    void Admit(UsageRecord record)
    {
        if (record.Pool != null || record.Policy.mode == UIPoolMode.NoCache) return;
        if (ResidentCount == MaxPools)
        {
            UsageRecord victim = null;
            foreach (var candidate in m_records.Values)
            {
                if (candidate.Pool == null || !candidate.Idle || candidate.State == UIPoolState.Pinned ||
                    candidate.State >= record.State) continue;
                if (victim == null || candidate.State < victim.State ||
                    candidate.State == victim.State && candidate.LastReturn < victim.LastReturn)
                    victim = candidate;
            }
            if (victim == null)
            {
                Trace(record, "名额已满");
                return;
            }
            DropPool(victim);
            Trace(victim, "被替换");
            LimitHistory();
        }
        Register(record);
    }

    void DropPool(UsageRecord record)
    {
        record.Pool.TrimTo(0);
        record.Pool = null;
        record.NextTrim = -1;
        ResidentCount--;
    }

    // 只统计空闲的无池记录，借出中的临时控件不受上限影响。
    void LimitHistory()
    {
        int count = 0;
        UsageRecord oldest = null;
        foreach (var record in m_records.Values)
        {
            if (record.Pool != null || !record.Idle) continue;
            count++;
            if (oldest == null || oldest.LastReturn > record.LastReturn) oldest = record;
        }
        // 每次调用至多新增一条历史。
        if (count > HistoryLimit)
        {
            m_records.Remove(oldest.Key);
            Trace(oldest, "移出历史");
        }
    }

    public void Sweep() => Sweep(Now);

    void Sweep(double now)
    {
        foreach (var record in m_records.Values)
        {
            if (!record.Idle) continue;
            if (record.State != UIPoolState.Pinned && now - record.IdleSince >= record.Policy.idleTTL)
            {
                if (record.Pool != null) DropPool(record);
                m_expired.Add(record.Key);
                Trace(record, "到期");
                continue;
            }
            while (record.NextTrim >= 0 && now >= record.NextTrim)
            {
                record.Trim();
                Trace(record, "缩容");
            }
        }
        foreach (string key in m_expired) m_records.Remove(key);
        m_expired.Clear();
    }

    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    void Trace(UsageRecord record, string action)
    {
#if UNITY_EDITOR
        if (m_events.Count == 96) m_events.Dequeue();
        m_events.Enqueue(new PoolEvent(Now, action, new Snapshot(record)));
#endif
    }

#if UNITY_EDITOR
    public void CopyInstanceIds(string key, bool borrowed, List<EntityId> ids)
    {
        ids.Clear();
        if (!m_records.TryGetValue(key, out var record)) return;
        if (borrowed) ids.AddRange(record.BorrowedIds);
        else record.Pool?.CopyIds(ids);
    }

    // 调试器只持有值快照，不能把池、预制体或窗口沿时间线保留下来。
    public readonly struct Snapshot
    {
        public readonly string Key;
        public readonly UIPoolState State;
        public readonly UITrimPolicy Policy;
        public readonly bool Resident;
        public readonly int Active, Free, Limit, Peak, Created, Reused, Rounds, Samples;
        public readonly double IdleSince, NextTrim, Period;
        public readonly long LastReturn;
        internal Snapshot(UsageRecord r)
        {
            Key = r.Key; State = r.State; Policy = r.Policy;
            Resident = r.Pool != null;
            Active = r.Active; Free = r.Pool?.Count ?? 0; Limit = Resident ? r.IdleLimit : 0;
            Peak = r.Peak; Created = r.Created; Reused = r.Reused;
            Rounds = r.Rounds; Samples = r.Gaps.Count;
            IdleSince = r.IdleSince; NextTrim = r.NextTrim; Period = r.Period; LastReturn = r.LastReturn;
        }
    }

    public readonly struct PoolEvent
    {
        public readonly double Time;
        public readonly string Action;
        public readonly Snapshot Status;
        internal PoolEvent(double time, string action, Snapshot status)
        { Time = time; Action = action; Status = status; }
    }

    readonly Queue<PoolEvent> m_events = new();
    public void ReadSnapshots(List<Snapshot> rows, List<PoolEvent> events)
    {
        rows.Clear();
        foreach (var record in m_records.Values) rows.Add(new Snapshot(record));
        events.Clear();
        events.AddRange(m_events);
    }
#endif
}
