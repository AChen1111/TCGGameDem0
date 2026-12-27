using System;
using System.Collections.Generic;
using System.Threading;
using AChen.Configuration;
using AChen.Networking;
using AChen.Player;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>按 Init 场景序列化顺序初始化，保留已完成的阶段，只重试失败的工作。</summary>
public class SingletonManager : PersistentMonoSingleton<SingletonManager>
{
    [SerializeField] List<MonoSingleton> m_singletons;
    [SerializeField] string m_sceneName;

    async UniTaskVoid Start()
    {
        var lifetime = destroyCancellationToken;
        try
        {
            await StepAsync("flow", 0f, token =>
            {
                GameFlow.Initialize();
                return UniTask.CompletedTask;
            }, lifetime);
            for (int i = 0; i < m_singletons.Count; i++)
            {
                var singleton = m_singletons[i];
                await StepAsync(singleton.GetType().Name, .6f * (i + 1) / m_singletons.Count,
                    singleton.InitializeAsync, lifetime);
            }

            string target = m_sceneName;
#if UNITY_EDITOR
            if (AChen.Duel.ClientTesting.DuelDebugScenario.IsQueued)
                target = AddressKeys.Scene.BattleScene;
#endif
            if (string.IsNullOrEmpty(target))
            {
                SceneTransitionOverlay.Hide();
                return;
            }
            if (target == AddressKeys.Scene.LogIn)
            {
                bool restored = await StepAsync("session", .65f, async token =>
                {
                    target = await GameFlow.GetStartupSceneAsync(token);
                }, lifetime, allowLogin: true);
                if (restored && target == AddressKeys.Scene.GameScene)
                {
                    restored = await StepAsync("activities", .78f,
                        PlayerSession.Instance.Activities.PrepareStartupAsync,
                        lifetime, allowLogin: true);
                }
                if (!restored)
                {
                    if (ContentSession.RestartRequired) return;
                    target = await ReturnToLoginAsync(lifetime);
                }
            }

            while (!await EnterSceneAsync(target, lifetime))
            {
                if (ContentSession.RestartRequired) return;
                target = await ReturnToLoginAsync(lifetime);
            }
            if (target == AddressKeys.Scene.GameScene)
                PlayerSession.Instance.Activities.BeginWatching();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }

    async UniTask<bool> EnterSceneAsync(string target, CancellationToken lifetime)
    {
        var kind = target == AddressKeys.Scene.GameScene ? SceneEntry.Kind.Lobby
            : target == AddressKeys.Scene.LogIn ? SceneEntry.Kind.Login : SceneEntry.Kind.Battle;
        bool allowLogin = kind == SceneEntry.Kind.Lobby;
        // 登录和大厅场景的 EventSystem 来自 UIFrame，必须在 Init 仍能响应重试时加载 UISettings。
        using var lease = new ResourceLease(nameof(SingletonManager));
        lease.Track(this);
        bool ready = await StepAsync("interface", .85f, async token =>
        {
            using var pending = new ResourceLease(nameof(SingletonManager));
            pending.Track(this);
            await AddressableLoader.Instance.LoadUISettings(SceneEntry.SettingsAddress(kind), pending)
                .AttachExternalCancellation(token);
            // 大厅入场动画等待两张背景图，和首屏配置一起在可重试的阶段加载。
            if (kind == SceneEntry.Kind.Lobby && PlayerSession.Instance.CurrentPlayer.BackgroundId is int backgroundId)
                await LobbyWallpaperView.LoadImagesAsync(backgroundId, pending, token);
            lease.ReplaceWith(pending);
        }, lifetime, allowLogin);
        if (!ready) return false;

        string name = kind == SceneEntry.Kind.Lobby ? "lobby" : kind == SceneEntry.Kind.Login ? "login" : "battle";
        // Unity 的 Single 场景激活无法中途撤回，必须等待完成或明确失败再切换目标。
        bool entered = await StepAsync(name, .9f, async token =>
        {
            await SceneLoader.LoadScene(target, progress: Cysharp.Threading.Tasks.Progress.Create<float>(
                progress => SceneTransitionOverlay.StartupProgress(.9f + .1f * progress)));
        }, lifetime, allowLogin, Timeout.Infinite);
        // SceneEntry.Start 取得自己的租约后再释放启动期间的持有。
        if (entered) await UniTask.NextFrame(cancellationToken: lifetime);
        return entered;
    }

    static async UniTask<string> ReturnToLoginAsync(CancellationToken lifetime)
    {
        await StepAsync("login", .85f, token =>
        {
            PlayerSession.Instance.ClearSession();
            return UniTask.CompletedTask;
        }, lifetime);
        return AddressKeys.Scene.LogIn;
    }

    static UniTask<bool> StepAsync(string name, float progress, Func<CancellationToken, UniTask> run,
        CancellationToken lifetime, bool allowLogin = false, int timeoutMilliseconds = StartupStage.TimeoutMilliseconds)
    {
        string stage = LocalizationService.GetText("ui.startup." + name);
        return StartupStage.RunWithRetryAsync(stage, token =>
        {
            SceneTransitionOverlay.StartupProgress(stage, progress);
            return run(token);
        }, (error, token) =>
        {
            ALog.LogError($"启动阶段失败 {stage}，{error}", ALogCategories.UI);
            if (ContentSession.RestartRequired)
            {
                SceneTransitionOverlay.Hide();
                ContentUpdatePrompt.ShowRestart();
                return UniTask.FromResult(false);
            }
            string title = LocalizationService.GetText("ui.startup.failed",
                new Dictionary<string, object> { ["stage"] = stage });
            string reason = error switch
            {
                TimeoutException => LocalizationService.GetText("ui.startup.timeout"),
                BackendApiException api => LocalizationService.GetText(api.UserMessage.Key, api.UserMessage.Arguments),
                _ => error.Message
            };
            return SceneTransitionOverlay.StartupRetryAsync(title + "\n" + reason, allowLogin, token);
        }, lifetime, timeoutMilliseconds);
    }
}
