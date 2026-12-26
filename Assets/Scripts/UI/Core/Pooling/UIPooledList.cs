using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>普通布局列表仅保留正在展示的租约，刷新时按数量差增减，空闲实例统一交给 UIPoolManager。</summary>
public sealed class UIPooledList<T> : IReadOnlyList<T> where T : MonoBehaviour, IUIPoolItem
{
    readonly List<UIPoolLease<T>> m_rows = new();
    public int Count => m_rows.Count;
    public T this[int index] => m_rows[index].Item;

    public void Resize(UIPoolManager pools, T prefab, Transform parent, int count)
    {
        while (Count > count) RemoveAt(Count - 1);
        while (Count < count) m_rows.Add(pools.Rent(prefab, parent));
    }

    public T Insert(UIPoolManager pools, T prefab, Transform parent, int index)
    {
        var lease = pools.Rent(prefab, parent);
        if (index < Count) lease.Item.transform.SetSiblingIndex(this[index].transform.GetSiblingIndex());
        m_rows.Insert(index, lease);
        return lease.Item;
    }

    public void RemoveAt(int index)
    {
        var lease = m_rows[index];
        m_rows.RemoveAt(index);
        lease.Dispose();
    }

    public void Clear()
    {
        while (Count > 0) RemoveAt(Count - 1);
    }

    public IEnumerator<T> GetEnumerator()
    {
        foreach (var lease in m_rows) yield return lease.Item;
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
