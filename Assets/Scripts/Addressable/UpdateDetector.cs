using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.Initialization;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;

public static class UpdateDetector
{
    public static bool IsComplete { get; private set; }

    public static async UniTask InitializeLocalAsync(Action<float> onProgress = null, CancellationToken token = default)
    {
        IsComplete = false;
        await InitializeAddressablesAsync(token);
        onProgress?.Invoke(1f);
        IsComplete = true;
        ALog.Log("使用本地 Addressables, 跳过远程目录.", ALogCategories.Net);
    }

    public static async UniTask DownloadAssets(string addressablesBaseUrl, Action<float> onProgress = null, CancellationToken token = default)
    {
        IsComplete = false;
        ConfigureContentBaseUrl(addressablesBaseUrl);

        await InitializeAddressablesAsync(token);
        string catalogUrl = AChen.Configuration.ContentSession.CatalogUrl;
        if (string.IsNullOrWhiteSpace(catalogUrl)) throw new InvalidOperationException("缺少发布目录地址");
        // 目录加载失败时仍需用旧定位器重新初始化。成功后只移除旧集合，保留新目录的哈希和动态定位器。
        var previous = new List<IResourceLocator>(Addressables.ResourceLocators);
        var catalog = Addressables.LoadContentCatalogAsync(catalogUrl, false);
        try
        {
            await WaitAsync(catalog, "加载发布资源目录", token);
            foreach (var locator in previous) Addressables.RemoveResourceLocator(locator);
        }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException)
        {
            // 释放句柄不会取消底层请求，迟到的旧目录不能覆盖新一轮启动的地址。
            catalog.Completed += abandoned =>
            {
                if (abandoned.Status == AsyncOperationStatus.Succeeded)
                    Addressables.RemoveResourceLocator(abandoned.Result);
            };
            throw;
        }
        finally { if (catalog.IsValid()) Addressables.Release(catalog); }

        var locations = StartupAssets(Addressables.ResourceLocators, PlayerPrefs.GetInt(LocalizationService.PreferenceKey, 0) == 1
            ? GameLanguage.English : GameLanguage.SimplifiedChinese);
        AsyncOperationHandle<long> sizeHandle = Addressables.GetDownloadSizeAsync(locations);
        long size;
        try
        {
            await WaitAsync(sizeHandle, "计算资源下载量", token);
            size = sizeHandle.Result;
        }
        finally { if (sizeHandle.IsValid()) Addressables.Release(sizeHandle); }
        if (size <= 0)
        {
            onProgress?.Invoke(1f);
            IsComplete = true;
            return;
        }

        AsyncOperationHandle handle = Addressables.DownloadDependenciesAsync(locations, false);
        try
        {
            await WaitAsync(handle, "下载发布资源", token, onProgress);
            onProgress?.Invoke(1f);
            IsComplete = true;
        }
        finally
        {
            Addressables.Release(handle);
        }
    }

    // 同一资源有地址、GUID、Label 三种入口。应按实际资源位置筛选，并让 Addressables 自行收集它们的依赖包。
    internal static List<IResourceLocation> StartupAssets(IEnumerable<IResourceLocator> locators, GameLanguage language)
    {
        string selected = "Atlas/Cards_" + CardPoolAddress.Locale(language) + "_";
        var required = new HashSet<IResourceLocation>();
        foreach (var locator in locators)
        foreach (var key in locator.Keys)
        {
            if (!locator.Locate(key, typeof(object), out var locations)) continue;
            foreach (var location in locations)
            {
                if (location.ResourceType == typeof(IAssetBundleResource)) continue;
                string address = location.PrimaryKey;
                if (address.StartsWith(CardPoolAddress.OriginalPrefix, StringComparison.Ordinal)) continue;
                if (address.StartsWith("Atlas/Cards_", StringComparison.Ordinal)
                    && !address.StartsWith(selected, StringComparison.Ordinal)) continue;
                required.Add(location);
            }
        }
        return new List<IResourceLocation>(required);
    }

    static async UniTask InitializeAddressablesAsync(CancellationToken token)
    {
        AsyncOperationHandle init = Addressables.InitializeAsync(false);
        try { await WaitAsync(init, "初始化 Addressables", token); }
        finally { if (init.IsValid()) Addressables.Release(init); }
    }

    static async UniTask WaitAsync(AsyncOperationHandle handle, string operation, CancellationToken token,
        Action<float> onProgress = null)
    {
        // 大包允许长时间下载，只有持续没有新增字节时才超时。
        var idle = Stopwatch.StartNew();
        long received = 0, nextSample = 100;
        while (!handle.IsDone)
        {
            // GetDownloadStatus 会遍历依赖，按 10 Hz 采样即可。
            if (idle.ElapsedMilliseconds >= nextSample)
            {
                var download = handle.GetDownloadStatus();
                if (download.DownloadedBytes > received)
                {
                    received = download.DownloadedBytes;
                    idle.Restart();
                    onProgress?.Invoke(download.Percent);
                }
                if (idle.ElapsedMilliseconds >= StartupStage.TimeoutMilliseconds)
                    throw new TimeoutException(operation + "等待超时");
                nextSample = idle.ElapsedMilliseconds + 100;
            }
            await UniTask.Yield(cancellationToken: token);
        }
        token.ThrowIfCancellationRequested();
        if (handle.Status != AsyncOperationStatus.Succeeded)
            throw new InvalidOperationException(operation + "失败", handle.OperationException);
    }

    public static void ConfigureContentBaseUrl(string addressablesBaseUrl)
    {
        if (!string.IsNullOrWhiteSpace(addressablesBaseUrl))
        {
            AddressablesRuntimeProperties.SetPropertyValue("AChen.ContentBaseUrl", addressablesBaseUrl.TrimEnd('/'));
        }
    }
}
