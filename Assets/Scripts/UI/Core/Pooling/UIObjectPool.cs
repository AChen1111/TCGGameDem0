using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

public interface IUIPoolItem
{
    void ResetForPool();
}

/// <summary>每次借用独立的凭据。旧回调即使再次 Dispose，也不能归还下一轮复用的同一对象。</summary>
public sealed class UIPoolLease<T> : IDisposable where T : MonoBehaviour, IUIPoolItem
{
    readonly UIPoolManager m_owner;
    readonly UsageRecord m_record;
    bool m_consumed;
    public T Item { get; }

    internal UIPoolLease(UIPoolManager owner, UsageRecord record, T item)
    {
        m_owner = owner;
        m_record = record;
        Item = item;
    }

    public void Dispose()
    {
        if (m_consumed) return;
        m_consumed = true;
        m_owner.Release(m_record, Item);
    }
}

internal sealed class UIObjectPool
{
    readonly Stack<MonoBehaviour> m_free = new();
    public int Count => m_free.Count;
#if UNITY_EDITOR
    public void CopyIds(List<EntityId> ids)
    {
        foreach (var item in m_free) ids.Add(item.gameObject.GetEntityId());
    }
#endif
    public bool TryTake(out MonoBehaviour item) => m_free.TryPop(out item);

    public bool TryStore(MonoBehaviour item, int limit, Transform storage)
    {
        if (Count >= limit) return false;
        item.transform.SetParent(storage, false);
        m_free.Push(item);
        return true;
    }

    public void TrimTo(int count)
    {
        while (Count > count) Discard(m_free.Pop());
    }

    internal static void Discard(MonoBehaviour item)
    {
        if (Application.isPlaying) Object.Destroy(item.gameObject);
        else Object.DestroyImmediate(item.gameObject);
    }
}

/// <summary>使用历史与池名额分离。被替换和未获名额的类型也能在下一轮升级。</summary>
internal sealed class UsageRecord
{
    public readonly string Key;
    public readonly UITrimPolicy Policy;
    public readonly Queue<double> Gaps = new();
#if UNITY_EDITOR
    public readonly HashSet<EntityId> BorrowedIds = new();
#endif
    public UIObjectPool Pool;
    public UIPoolState State;
    public int Active, Peak, Rounds, Created, Reused;
    public long LastReturn;
    public double IdleSince = -1, NextTrim = -1, Period;
    public bool Idle => Active == 0 && IdleSince >= 0;
    public int IdleLimit => State == UIPoolState.Observing ? Policy.observeLimit : Policy.maxIdle;

    public UsageRecord(string key, UITrimPolicy policy)
    {
        Key = key;
        Policy = policy;
        State = policy.mode == UIPoolMode.Pinned ? UIPoolState.Pinned : UIPoolState.Observing;
    }

    public void BeginRound(double now)
    {
        if (IdleSince >= 0 && Policy.mode != UIPoolMode.NoCache)
        {
            double gap = now - IdleSince;
            if (Gaps.Count == Policy.sampleLimit) Gaps.Dequeue();
            Gaps.Enqueue(gap);
            if (State == UIPoolState.Observing && gap <= Policy.hotWindow)
                State = UIPoolState.Hot;
        }
        IdleSince = NextTrim = -1;
        Rounds++;
    }

    public void EndRound(double now, long sequence)
    {
        IdleSince = now;
        LastReturn = sequence;
        if (Pool == null || State == UIPoolState.Observing) return;
        Period = Policy.EstimatePeriod(Gaps);
        NextTrim = now + Period;
    }

    public void Trim()
    {
        Pool.TrimTo(UITrimPolicy.TargetCount(Pool.Count));
        if (Pool.Count > 1) NextTrim += Period;
        else
        {
            if (State == UIPoolState.Hot)
            {
                State = UIPoolState.Observing;
                Pool.TrimTo(Policy.observeLimit);
            }
            NextTrim = -1;
        }
    }
}
