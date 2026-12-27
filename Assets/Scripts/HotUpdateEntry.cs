using System;
using System.Threading;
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
        var lifetime = Application.exitCancellationToken;
        string stage = "准备启动环境";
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
            stage = "检查游戏资源";
            await StartupStage.RunAsync(stage, token =>
            {
                void Progress(float value) => onProgress?.Invoke(value * .8f);
                return string.IsNullOrEmpty(addressablesBaseUrl)
                    ? UpdateDetector.InitializeLocalAsync(Progress, token)
                    : UpdateDetector.DownloadAssets(addressablesBaseUrl, Progress, token);
            }, lifetime, Timeout.Infinite); // 下载过程按无进度时长判断超时。

            stage = "加载游戏配置";
            await StartupStage.RunAsync(stage, token => AChen.Networking.LocalGameConfiguration.InitializeAsync(
                value => onProgress?.Invoke(.8f + value * .15f), token), lifetime);
            stage = "加载过场界面";
            await StartupStage.RunAsync(stage, SceneTransitionOverlay.PreloadAsync, lifetime);
            onProgress?.Invoke(.98f);
            ALog.Log("业务配置已就绪. HotUpdate=" + StartupRevision + "; LogPolicy=" + ALog.PolicyRevision + "; Content=" + context.ReleaseId, ALogCategories.Net);
            // 初始化场景中的业务逻辑依赖上面的配置，因此必须等待配置就绪再加载。
            stage = "进入初始化场景";
            await StartupStage.RunAsync(stage, LoadInitSceneAsync, lifetime, Timeout.Infinite);
            onProgress?.Invoke(1f);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception exception)
        {
            ALog.LogError($"启动阶段失败 {stage}，{exception}", ALogCategories.Net);
            onError?.Invoke(new LocalizedMessage("err.addressables_update_failed",
                new System.Collections.Generic.Dictionary<string, object> { ["message"] = stage + " · " + exception.Message }));
        }
    }

    static async UniTask LoadInitSceneAsync(CancellationToken token)
    {
        var initScene = Addressables.LoadSceneAsync(InitSceneAddress, LoadSceneMode.Single);
        await initScene.Task;
        token.ThrowIfCancellationRequested();
        if (initScene.Status != UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationStatus.Succeeded)
        {
            var error = initScene.OperationException;
            Addressables.Release(initScene);
            throw new InvalidOperationException("初始化场景加载失败", error);
        }
    }
}
