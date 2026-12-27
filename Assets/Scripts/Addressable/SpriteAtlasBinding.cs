// [UNITY-SKILL:SPRITEATLAS]
using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.U2D;

/// <summary>由 Unity 请求注册的图集常驻，按卡名主动读取的图集跟随界面租约。</summary>
internal sealed class SpriteAtlasBinding : IDisposable
{
    readonly ResourceLease m_registered = new(nameof(SpriteAtlasManager), resident: true);
    AtlasAddressableCatalog m_catalog;
    AddressableResourceCache m_resources;
    int m_generation;

    internal void Bind(AtlasAddressableCatalog catalog, AddressableResourceCache resources)
    {
        m_catalog = catalog;
        catalog.BuildOriginalMap();
        m_resources = resources;
        SpriteAtlasManager.atlasRequested += OnRequested;
    }

    internal async UniTask<CardArtwork> LoadCardAsync(string tag, string pool, string id, ResourceLease lease)
    {
        var atlas = await m_resources.Acquire<SpriteAtlas>(tag, m_catalog.Get(tag), lease, 30);
        return atlas.Card(pool, id);
    }

    internal async UniTask<CardArtwork> LoadOriginalAsync(string address, ResourceLease lease)
    {
        // 高清图用完就归还，翻页和放大交接期间由各自的租约保护同一纹理。
        var resource = await m_resources.Acquire<Texture2D>(address, m_catalog.Original(address), lease, 0);
        return new CardArtwork((Texture2D)resource.Handle.Result, resource);
    }

    void OnRequested(string tag, Action<SpriteAtlas> register) => RegisterAsync(tag, register, m_generation).Forget();

    async UniTaskVoid RegisterAsync(string tag, Action<SpriteAtlas> register, int generation)
    {
        var atlas = await m_resources.Load<SpriteAtlas>(tag, m_catalog.Get(tag), m_registered, 0);
        if (generation == m_generation) register(atlas);
    }

    public void Dispose()
    {
        ++m_generation;
        SpriteAtlasManager.atlasRequested -= OnRequested;
        m_registered.Dispose();
    }
}
