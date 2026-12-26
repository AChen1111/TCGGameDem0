using System;
using AChen.Configuration;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.SceneManagement;

/// <summary>热更新程序集的启动入口：准备资源与业务配置，再进入初始化场景。</summary>
public static class HotUpdateEntry
{
    public const string InitSceneAddress = "Init";
    public const string StartupRevision = "migration-b";

    public static void Boot(Action<float> onProgress, StartupContext context, Action<LocalizedMessage> onError)
    {
#if UNITY_ANDROID || UNITY_IOS
        Application.targetFrameRate = (int)Math.Ceiling(Screen.currentResolution.refreshRateRatio.value);
#endif
#if UNITY_EDITOR
        // 关闭域重载时，Addressables 会在退出 Play 的 delayCall 中标记重建。
        // 等这一批编辑器回调完成，再开始同一轮的初始化与配置加载。
        if (UnityEditor.EditorSettings.enterPlayModeOptionsEnabled &&
            UnityEditor.EditorSettings.enterPlayModeOptions.HasFlag(UnityEditor.EnterPlayModeOptions.DisableDomainReload))
        {
            var lifetime = Application.exitCancellationToken;
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (!lifetime.IsCancellationRequested) BootAsync(onProgress, context, onError).Forget();
            };
            return;
        }
#endif
        BootAsync(onProgress, context, onError).Forget();
    }

    static async UniTaskVoid BootAsync(
        Action<float> onProgress,
        StartupContext context,
        Action<LocalizedMessage> onError)
    {
        try
        {
            // 先清理静态事件、缓存和流程状态，避免本次启动继续使用上次运行留下的数据。
            ALogSettings.ResetState();
            AChen.Events.EventCenter.ResetState();
            GameFlow.ResetState();
            SceneTransitionOverlay.ResetState();
            Spine.Unity.AttachmentTools.AtlasUtilities.ClearCache();
            AChen.Networking.LocalGameConfiguration.ResetState();
            LocalizationService.ResetState();
            ContentSession.Bind(context);
            // 资源来源由主包传入的启动上下文决定；没有远端地址时使用本地目录。
            string addressablesBaseUrl = context.AddressablesBaseUrl;
            if (string.IsNullOrEmpty(addressablesBaseUrl))
            {
                await UpdateDetector.InitializeLocalAsync(value => onProgress?.Invoke(value * 0.8f));
            }
            else
            {
                await UpdateDetector.DownloadAssets(addressablesBaseUrl, value => onProgress?.Invoke(value * 0.8f));
            }
            // 资源准备占前 80%，配置加载占后续 19%；进入场景后才报告完整进度。
            await AChen.Networking.LocalGameConfiguration.InitializeAsync(value => onProgress?.Invoke(0.8f + value * 0.19f));
            await SceneTransitionOverlay.PreloadAsync();
            ALog.Log("业务配置已就绪. HotUpdate=" + StartupRevision + "; LogPolicy=" + ALog.PolicyRevision + "; Content=" + context.ReleaseId, ALogCategories.Net);
            // 初始化场景中的业务逻辑依赖上面的配置，因此必须等待配置就绪再加载。
            var initScene = Addressables.LoadSceneAsync(InitSceneAddress, LoadSceneMode.Single);
            await initScene.Task;
            onProgress?.Invoke(1f);
            if (initScene.Status != UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationStatus.Succeeded)
            {
                var error = initScene.OperationException;
                Addressables.Release(initScene);
                throw new InvalidOperationException("初始化场景加载失败", error);
            }
        }
        catch (Exception exception)
        {
            ALog.LogError("启动内容加载失败. Error=" + exception.Message, ALogCategories.Net);
            onError?.Invoke(new LocalizedMessage("err.addressables_update_failed",
                new System.Collections.Generic.Dictionary<string, object> { ["message"] = exception.Message }));
        }
    }
}
