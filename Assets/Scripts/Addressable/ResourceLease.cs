using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>一个界面或列表项的使用权。同一租约中相同的图集只计一次，归还后可再次绑定。</summary>
public sealed class ResourceLease : IDisposable
{
    readonly List<AddressableResource> m_assets = new();
    public string Owner { get; }
#if UNITY_EDITOR
    internal string Path { get; private set; } = "";
#endif

    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    internal void Track(Component view)
    {
#if UNITY_EDITOR
        Path = UnityEditor.AnimationUtility.CalculateTransformPath(view.transform, null);
#endif
    }

    internal bool Resident { get; }
    public ResourceLease(string owner) => Owner = owner;
    internal ResourceLease(string owner, bool resident) : this(owner) => Resident = resident;

    internal void Add(AddressableResource asset)
    {
        if (asset.Owners.Add(this)) m_assets.Add(asset);
    }

    internal void Forget(AddressableResource asset) => m_assets.Remove(asset);

    // 成组加载的图片全部就绪后再替换，失败或取消不会提前放掉正在显示的图片。
    public void ReplaceWith(ResourceLease next)
    {
        Dispose();
        foreach (var asset in next.m_assets) Add(asset);
        next.Dispose();
    }

    public void Dispose()
    {
        foreach (var asset in m_assets)
        {
            asset.Owners.Remove(this);
            if (asset.Owners.Count == 0) asset.IdleSince = Time.unscaledTimeAsDouble;
        }
        m_assets.Clear();
    }
}
