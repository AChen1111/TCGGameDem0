using System;
using System.Collections;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.TestTools;
using AChen.Configuration;
using NUnit.Framework;

public sealed class StartupBoundaryTests
{
    [UnityTest]
    public IEnumerator Retry_waits_for_cleanup_and_runs_only_the_failed_stage() => UniTask.ToCoroutine(async () =>
    {
        int attempts = 0;
        int cleanups = 0;
        int prompts = 0;
        bool completed = await StartupStage.RunWithRetryAsync("catalog", async token =>
        {
            try
            {
                attempts++;
                await UniTask.Yield(token);
                if (attempts == 1) throw new FormatException("bad catalog");
            }
            finally { cleanups++; }
        }, (error, token) =>
        {
            prompts++;
            Assert.That(error, Is.TypeOf<FormatException>());
            Assert.That(cleanups, Is.EqualTo(attempts));
            return UniTask.FromResult(true);
        }, CancellationToken.None);
        Assert.That(completed, Is.True);
        Assert.That(attempts, Is.EqualTo(2));
        Assert.That(prompts, Is.EqualTo(1));
    });

    [UnityTest]
    public IEnumerator Timeout_reaches_login_choice_and_stops_the_failed_step() => UniTask.ToCoroutine(async () =>
    {
        bool cleaned = false;
        bool completed = await StartupStage.RunWithRetryAsync("session", async token =>
        {
            try { await UniTask.Delay(2000, DelayType.Realtime, cancellationToken: token); }
            finally { cleaned = true; }
        }, (error, token) =>
        {
            Assert.That(error, Is.TypeOf<TimeoutException>());
            Assert.That(token.IsCancellationRequested, Is.False);
            Assert.That(cleaned, Is.True);
            return UniTask.FromResult(false);
        }, CancellationToken.None, timeoutMilliseconds: 1);
        Assert.That(completed, Is.False);
    });

    [UnityTest]
    public IEnumerator Lifetime_cancellation_never_opens_a_retry_dialog() => UniTask.ToCoroutine(async () =>
    {
        using var lifetime = new CancellationTokenSource();
        var result = await StartupStage.RunWithRetryAsync("config", token =>
        {
            lifetime.Cancel();
            return UniTask.FromCanceled(token);
        }, (error, token) => throw new AssertionException("A destroyed scene cannot show a prompt."),
            lifetime.Token).SuppressCancellationThrow();
        Assert.That(result.IsCanceled, Is.True);
    });

    [Test]
    public void Main_package_resources_do_not_depend_on_hot_update_scripts()
    {
        foreach (string guid in UnityEditor.AssetDatabase.FindAssets("", new[] { "Assets/Resources" }))
        {
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            foreach (string dependency in UnityEditor.AssetDatabase.GetDependencies(path))
            {
                var script = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEditor.MonoScript>(dependency);
                var type = script == null ? null : script.GetClass();
                if (type != null) Assert.AreNotEqual("HotUpdate", type.Assembly.GetName().Name, path + " -> " + dependency);
            }
        }
        var settings = UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings;
        string overlayGuid = UnityEditor.AssetDatabase.AssetPathToGUID("Assets/UI/Prefab/Common/LoadIN.prefab");
        Assert.IsNotEmpty(overlayGuid);
        Assert.AreEqual(SceneTransitionOverlay.Address, settings.FindAssetEntry(overlayGuid).address);
    }

    [Test]
    public void Business_and_vendor_types_are_loaded_from_hot_update()
    {
        foreach (var type in new[] { typeof(CardCatalog), typeof(CardAttribute), typeof(LocalizationService),
            typeof(LocalizedText), typeof(LocalizationSettings), typeof(BinaryTable), typeof(GameConfigTables),
            typeof(PublishedGameConfig), typeof(ConfigArtifacts), typeof(ContentSession), typeof(ALog),
            typeof(ALogSettings), typeof(Table.CardRow), typeof(Table.TranslationRow), typeof(ScreenFitter),
            typeof(Spine.Unity.SkeletonGraphic), typeof(SuperScrollView.LoopListView2), typeof(SafeAreaAdapter) })
            Assert.AreEqual("HotUpdate", type.Assembly.GetName().Name, type.FullName);
    }

    [Test]
    public void Bootstrap_and_contract_assemblies_do_not_reference_business()
    {
        foreach (var assembly in new[] { typeof(LoadDll).Assembly, typeof(StartupContext).Assembly })
        {
            var references = assembly.GetReferencedAssemblies().Select(x => x.Name).ToArray();
            foreach (string name in new[] { "HotUpdate", "spine-unity", "spine-csharp", "SuperScrollView", "UIAdapter", "UniTask", "LitMotion" })
                CollectionAssert.DoesNotContain(references, name, assembly.GetName().Name);
        }
        Assert.AreEqual("TCG.Bootstrap", typeof(LoadDll).Assembly.GetName().Name);
    }

    [Test]
    public void Startup_message_can_be_formatted_without_translation_configuration()
    {
        var message = new LocalizedMessage("err.test", new System.Collections.Generic.Dictionary<string, object> { ["file"] = "HotUpdate.dll" });
        StringAssert.Contains("err.test", message.ToString());
        StringAssert.Contains("HotUpdate.dll", message.ToString());
    }

    [Test]
    public void Hot_update_entry_uses_the_minimal_context_contract()
    {
        Assert.NotNull(typeof(HotUpdateEntry).GetMethod("Boot", new[] { typeof(Action<float>), typeof(StartupContext), typeof(Action<LocalizedMessage>) }));
    }
}
