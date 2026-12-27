using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

public partial class AddressableLoader : PersistentMonoSingleton<AddressableLoader>
{
    [SerializeField] AssetReferenceT<SpriteAddressableCatalog> m_spriteCatalogRef;
    [SerializeField] AssetReferenceT<PrefabAddressableCatalog> m_prefabCatalogRef;
    [SerializeField] AssetReferenceT<SceneAddressableCatalog> m_sceneCatalogRef;
    [SerializeField] AssetReferenceT<UISettingsAddressableCatalog> m_uiSettingsCatalogRef;
    [SerializeField] AssetReferenceT<AtlasAddressableCatalog> m_atlasCatalogRef;
    readonly AddressableResourceCache m_resources = new();
    readonly ResourceLease m_catalogs = new(nameof(AddressableLoader), resident: true);
    readonly SpriteAtlasBinding m_atlases = new();
    AvatarAtlas m_avatarAtlas;

    SpriteAddressableCatalog m_spriteCatalog;
    PrefabAddressableCatalog m_prefabCatalog;
    SceneAddressableCatalog m_sceneCatalog;
    UISettingsAddressableCatalog m_uiSettingsCatalog;

    readonly Dictionary<string, AsyncOperationHandle<SceneInstance>> m_sceneHandles = new();

    public override async UniTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var catalogs = await UniTask.WhenAll(
                LoadCatalog(m_spriteCatalogRef), LoadCatalog(m_prefabCatalogRef),
                LoadCatalog(m_sceneCatalogRef), LoadCatalog(m_uiSettingsCatalogRef),
                LoadCatalog(m_atlasCatalogRef)).AttachExternalCancellation(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            m_spriteCatalog = catalogs.Item1;
            m_prefabCatalog = catalogs.Item2;
            m_sceneCatalog = catalogs.Item3;
            m_uiSettingsCatalog = catalogs.Item4;
            m_spriteCatalog.BuildMap();
            m_prefabCatalog.BuildMap();
            m_sceneCatalog.BuildMap();
            m_uiSettingsCatalog.BuildMap();
            catalogs.Item5.BuildMap();
            m_atlases.Bind(catalogs.Item5, m_resources);
        }
        catch
        {
            OnRelease();
            throw;
        }
    }

    UniTask<T> LoadCatalog<T>(AssetReferenceT<T> reference) where T : UnityEngine.Object =>
        m_resources.Load<T>(typeof(T).Name, reference, m_catalogs, 0);

    internal AvatarAtlas Portraits(Shader shader) => m_avatarAtlas ??= new AvatarAtlas(shader, LoadSprite);

    void Update()
    {
        var now = Time.unscaledTimeAsDouble;
        if (m_avatarAtlas != null)
        {
            m_avatarAtlas.Tick(now);
            if (m_avatarAtlas.PageCount == 0)
            {
                m_avatarAtlas.Dispose();
                m_avatarAtlas = null;
            }
        }
        m_resources.Sweep(now);
    }

    public UniTask<Sprite> LoadSprite(string assetName, ResourceLease lease, int idleSeconds = 60) =>
        m_resources.Load<Sprite>(assetName, m_spriteCatalog.Get(assetName), lease, idleSeconds);

    public UniTask<CardArtwork> LoadCardArtwork(string tag, string pool, string id, ResourceLease lease) =>
        m_atlases.LoadCardAsync(tag, pool, id, lease);

    internal UniTask<CardArtwork> LoadCardOriginal(string address, ResourceLease lease) =>
        m_atlases.LoadOriginalAsync(address, lease);

    public UniTask<GameObject> LoadPrefab(string assetName, ResourceLease lease) =>
        m_resources.Load<GameObject>(assetName, m_prefabCatalog.Get(assetName), lease, 60);

    public UniTask<UISettings> LoadUISettings(string assetName, ResourceLease lease) =>
        m_resources.Load<UISettings>(assetName, m_uiSettingsCatalog.Get(assetName), lease, 0);

    public async UniTask<SceneInstance> LoadScene(
        string assetName,
        LoadSceneMode loadMode = LoadSceneMode.Single,
        IProgress<float> progress = null)
    {
        if (m_sceneHandles.TryGetValue(assetName, out var existing) && existing.IsValid())
        {
            try
            {
                // 同一场景可能仍在加载中，不能直接读取尚未完成的 Result。
                SceneInstance cachedScene = await AwaitScene(existing, progress);
                if (cachedScene.Scene.isLoaded)
                {
                    return cachedScene;
                }
            }
            catch
            {
                m_sceneHandles.Remove(assetName);
                if (existing.IsValid())
                {
                    Addressables.Release(existing);
                }
                throw;
            }

            Addressables.Release(existing);
            m_sceneHandles.Remove(assetName);
        }

        var handle = Addressables.LoadSceneAsync(m_sceneCatalog.Get(assetName), loadMode);
        m_sceneHandles[assetName] = handle;
        try
        {
            SceneInstance scene = await AwaitScene(handle, progress);
            if (loadMode == LoadSceneMode.Single)
            {
                ReleaseUnloadedSceneHandles(assetName);
            }
            return scene;
        }
        catch
        {
            m_sceneHandles.Remove(assetName);
            if (handle.IsValid())
            {
                Addressables.Release(handle);
            }
            throw;
        }
    }

    // 丢掉同名缓存后再 Single 加载, 否则会直接返回已打开的大厅.
    public async UniTask<SceneInstance> ReloadScene(string assetName, IProgress<float> progress = null)
    {
        AsyncOperationHandle<SceneInstance> previous = default;
        bool hadPrevious = m_sceneHandles.TryGetValue(assetName, out previous);
        if (hadPrevious)
        {
            m_sceneHandles.Remove(assetName);
        }

        var handle = Addressables.LoadSceneAsync(m_sceneCatalog.Get(assetName), LoadSceneMode.Single);
        m_sceneHandles[assetName] = handle;
        try
        {
            SceneInstance scene = await AwaitScene(handle, progress);
            ReleaseUnloadedSceneHandles(assetName);
            if (hadPrevious && previous.IsValid())
            {
                Addressables.Release(previous);
            }

            return scene;
        }
        catch
        {
            m_sceneHandles.Remove(assetName);
            if (handle.IsValid())
            {
                Addressables.Release(handle);
            }

            throw;
        }
    }

    public async UniTask UnloadScene(string assetName)
    {
        if (!m_sceneHandles.TryGetValue(assetName, out var handle) || !handle.IsValid())
        {
            return;
        }

        m_sceneHandles.Remove(assetName);
        await Addressables.UnloadSceneAsync(handle).Task;
    }

    protected override void OnRelease()
    {
        m_avatarAtlas?.Dispose();
        m_avatarAtlas = null;
        m_atlases.Dispose();
        m_catalogs.Dispose();
        m_resources.Dispose();
    }

    static async UniTask<SceneInstance> AwaitScene(
        AsyncOperationHandle<SceneInstance> handle,
        IProgress<float> progress)
    {
        while (!handle.IsDone)
        {
            progress?.Report(handle.PercentComplete);
            await UniTask.Yield();
        }

        SceneInstance scene = await handle.Task;
        if (handle.Status != AsyncOperationStatus.Succeeded) throw handle.OperationException;
        progress?.Report(1f);
        return scene;
    }

    void ReleaseUnloadedSceneHandles(string loadedAssetName)
    {
        var staleNames = new List<string>();
        foreach (var pair in m_sceneHandles)
        {
            if (pair.Key == loadedAssetName) continue;
            if (!pair.Value.IsValid())
            {
                staleNames.Add(pair.Key);
                continue;
            }

            if (!pair.Value.IsDone || pair.Value.Result.Scene.isLoaded)
            {
                continue;
            }

            Addressables.Release(pair.Value);
            staleNames.Add(pair.Key);
        }

        for (int i = 0; i < staleNames.Count; i++)
        {
            m_sceneHandles.Remove(staleNames[i]);
        }
    }
}
