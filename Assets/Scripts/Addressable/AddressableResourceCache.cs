using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.U2D;
using Object = UnityEngine.Object;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HotUpdate.Editor.Tests")]
#endif

internal sealed class AddressableResource
{
    internal readonly (Type Type, string Name) Key;
    internal readonly AsyncOperationHandle Handle;
    internal readonly HashSet<ResourceLease> Owners = new();
    internal readonly string Guid;
    internal int IdleSeconds;
    internal double IdleSince;
    readonly Dictionary<(string Pool, string Id), CardArtwork> m_cards;

    public AddressableResource((Type, string) key, string guid, AsyncOperationHandle handle, int idleSeconds)
    {
        Key = key;
        Guid = guid;
        Handle = handle;
        IdleSeconds = idleSeconds;
        if (Key.Type == typeof(SpriteAtlas)) m_cards = new();
    }

    internal bool Releasable => Owners.Count == 0 && Handle.IsDone;
    internal bool Expired(double now) => Owners.Count == 0 && now >= IdleSince + IdleSeconds;

    internal CardArtwork Card(string pool, string id)
    {
        if (m_cards.TryGetValue((pool, id), out var artwork)) return artwork;
        var sprite = ((SpriteAtlas)Handle.Result).GetSprite(pool + "_" + id);
        try
        {
            artwork = new CardArtwork(sprite, this);
            m_cards.Add((pool, id), artwork);
            return artwork;
        }
        finally
        {
            // GetSprite 创建的是克隆。CardArtwork 只保存共享纹理和 UV。
            Object.Destroy(sprite);
        }
    }

    internal void Release()
    {
        foreach (var owner in Owners) owner.Forget(this);
        Owners.Clear();
        if (Key.Type == typeof(SpriteAtlas)) m_cards.Clear();
        Addressables.Release(Handle);
    }

#if UNITY_EDITOR
    internal int CardCount => Key.Type == typeof(SpriteAtlas) ? m_cards.Count : 0;
    internal IEnumerable<Texture> Pages
    {
        get
        {
            if (Key.Type == typeof(SpriteAtlas))
                foreach (var card in m_cards.Values) yield return card.Texture;
        }
    }
#endif
}

internal sealed class AddressableResourceCache : IDisposable
{
    readonly Dictionary<(Type, string), AddressableResource> m_assets = new();
    readonly List<AddressableResource> m_expired = new();
    readonly HashSet<AddressableResource> m_transientImages = new();
    double m_nextSweep;
    double m_nextImageSweep;

    internal async UniTask<AddressableResource> Acquire<T>(string name, AssetReference reference, ResourceLease owner, int idleSeconds)
        where T : Object
    {
        var key = (typeof(T), name);
        // 延迟复用已加载的资源。上一次请求中途取消且已无人等待时，重试应重新发起加载。
        if (m_assets.TryGetValue(key, out var asset) && asset.Owners.Count == 0 && !asset.Handle.IsDone)
            Evict(asset);
        if (!m_assets.TryGetValue(key, out asset))
            asset = Track(name, reference.AssetGUID, Addressables.LoadAssetAsync<T>(reference), idleSeconds);
        // 在第一次 await 之前登记，归还控件时即可取消持有，其他使用方仍能等到同一个结果。
        owner.Add(asset);
        asset.IdleSeconds = Math.Max(asset.IdleSeconds, idleSeconds);
        try
        {
            if (!asset.Handle.IsDone) await asset.Handle.Task;
            if (!m_assets.TryGetValue(key, out var loaded) || loaded != asset) throw new OperationCanceledException();
            if (asset.Handle.Status != AsyncOperationStatus.Succeeded) throw asset.Handle.OperationException;
            return asset;
        }
        catch
        {
            if (m_assets.TryGetValue(key, out var current) && current == asset) Evict(asset);
            throw;
        }
    }

    internal AddressableResource Track<T>(string name, string guid, AsyncOperationHandle<T> handle, int idleSeconds)
        where T : Object
    {
        var asset = new AddressableResource((typeof(T), name), guid, handle, idleSeconds);
        m_assets.Add(asset.Key, asset);
        if ((typeof(T) == typeof(Sprite) || typeof(T) == typeof(Texture2D)) && idleSeconds == 0)
            m_transientImages.Add(asset);
        return asset;
    }

    internal async UniTask<T> Load<T>(string name, AssetReference reference, ResourceLease owner, int idleSeconds)
        where T : Object => (T)(await Acquire<T>(name, reference, owner, idleSeconds)).Handle.Result;

    internal void Sweep(double now)
    {
        if (now >= m_nextSweep)
        {
            m_nextSweep = now + 1;
            foreach (var asset in m_assets.Values)
                if (asset.Expired(now)) m_expired.Add(asset);
        }
        else
        {
            // 快速翻看高清卡、头像框时，只检查零缓存期的图片。
            if (m_transientImages.Count == 0 || now < m_nextImageSweep) return;
            foreach (var image in m_transientImages)
                if (image.Expired(now)) m_expired.Add(image);
        }
        m_nextImageSweep = now + .1;
        foreach (var asset in m_expired) Evict(asset);
        m_expired.Clear();
    }

    void Evict(AddressableResource asset)
    {
        m_assets.Remove(asset.Key);
        m_transientImages.Remove(asset);
        asset.Release();
    }

    public void Dispose()
    {
        foreach (var asset in m_assets.Values) asset.Release();
        m_assets.Clear();
        m_transientImages.Clear();
    }

#if UNITY_EDITOR
    internal IEnumerable<AddressableResource> Assets => m_assets.Values;
    internal bool ReleaseIdle(AddressableResource asset)
    {
        if (!m_assets.TryGetValue(asset.Key, out var current) || current != asset || !asset.Releasable) return false;
        Evict(asset);
        return true;
    }
#endif
}
