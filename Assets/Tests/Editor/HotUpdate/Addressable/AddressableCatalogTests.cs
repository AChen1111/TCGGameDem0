using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.Initialization;
using UnityEngine.ResourceManagement.ResourceProviders;

public class AddressableCatalogTests
{
    SpriteAddressableCatalog m_catalog;

    [SetUp]
    public void SetUp()
    {
        m_catalog = ScriptableObject.CreateInstance<SpriteAddressableCatalog>();
    }

    [TearDown]
    public void TearDown()
    {
        if (m_catalog != null)
        {
            UnityEngine.Object.DestroyImmediate(m_catalog);
        }
    }

    [Test]
    public void BuildMap_Get_ReturnsReference()
    {
        var reference = new AssetReferenceSprite("");
        m_catalog.EditorSetEntries(new List<AddressableEntry<AssetReferenceSprite>>
        {
            new AddressableEntry<AssetReferenceSprite> { assetName = "hero", reference = reference },
        });
        m_catalog.BuildMap();

        Assert.AreSame(reference, m_catalog.Get("hero"));
    }

    [Test]
    public void BuildMap_DuplicateName_Throws()
    {
        m_catalog.EditorSetEntries(new List<AddressableEntry<AssetReferenceSprite>>
        {
            new AddressableEntry<AssetReferenceSprite> { assetName = "hero", reference = new AssetReferenceSprite("") },
            new AddressableEntry<AssetReferenceSprite> { assetName = "hero", reference = new AssetReferenceSprite("") },
        });

        Assert.Throws<ArgumentException>(() => m_catalog.BuildMap());
    }

    [Test]
    public void Get_MissingName_Throws()
    {
        m_catalog.EditorSetEntries(new List<AddressableEntry<AssetReferenceSprite>>());
        m_catalog.BuildMap();

        Assert.Throws<KeyNotFoundException>(() => m_catalog.Get("missing"));
    }

    [Test]
    public void EditorAdd_ThenGet_ReturnsReference()
    {
        var reference = new AssetReferenceSprite("");
        m_catalog.EditorAdd("hero", reference);
        m_catalog.BuildMap();

        Assert.AreSame(reference, m_catalog.Get("hero"));
    }

    [Test]
    public void EditorAdd_SameName_ReplacesReference()
    {
        var first = new AssetReferenceSprite("a");
        var second = new AssetReferenceSprite("b");
        m_catalog.EditorAdd("hero", first);
        m_catalog.EditorAdd("hero", second);
        m_catalog.BuildMap();

        Assert.AreSame(second, m_catalog.Get("hero"));
    }

    [Test]
    public void ConcreteCatalogs_CreateInstance()
    {
        var prefab = ScriptableObject.CreateInstance<PrefabAddressableCatalog>();
        var scene = ScriptableObject.CreateInstance<SceneAddressableCatalog>();
        var uiSettings = ScriptableObject.CreateInstance<UISettingsAddressableCatalog>();
        try
        {
            prefab.BuildMap();
            scene.BuildMap();
            uiSettings.BuildMap();
            Assert.IsNotNull(prefab);
            Assert.IsNotNull(scene);
            Assert.IsNotNull(uiSettings);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(prefab);
            UnityEngine.Object.DestroyImmediate(scene);
            UnityEngine.Object.DestroyImmediate(uiSettings);
        }
    }

    [Test]
    public void UpdateDetector_LivesInHotUpdateAssembly()
    {
        Assert.AreEqual("HotUpdate", typeof(UpdateDetector).Assembly.GetName().Name);
        Assert.IsFalse(UpdateDetector.IsComplete);
    }

    [Test]
    public void UpdateDetector_ConfiguresReleaseScopedContentBaseUrl()
    {
        UpdateDetector.ConfigureContentBaseUrl("https://cdn.example.test/release/Addressables/");
        Assert.AreEqual(
            "https://cdn.example.test/release/Addressables",
            AddressablesRuntimeProperties.EvaluateString("{AChen.ContentBaseUrl}"));
    }

    [Test]
    public void UiGroupForPath_RoutesFolders()
    {
        Assert.AreEqual(AddressableCatalogSetup.RemoteUiHallGroup,
            AddressableCatalogSetup.UiGroupForPath("Assets/UI/Prefab/Event/LoginBonus/Foo.asset"));
        Assert.AreEqual(AddressableCatalogSetup.RemoteUiAtlasGroup,
            AddressableCatalogSetup.UiGroupForPath("Assets/UI/Sprite/Card/sprite.png"));
        Assert.AreEqual(AddressableCatalogSetup.RemoteSharedGroup,
            AddressableCatalogSetup.UiGroupForPath("Assets/UI/Prefab/BaseUI/UIFrame.prefab"));
        Assert.AreEqual(AddressableCatalogSetup.RemoteUiHallGroup,
            AddressableCatalogSetup.UiGroupForPath("Assets/UI/Prefab/Hall/PreGameUI/PreGameSceneUI.asset"));
        Assert.AreEqual(AddressableCatalogSetup.RemoteSharedGroup,
            AddressableCatalogSetup.UiGroupForPath(AddressableCatalogSetup.FontsFolder));
        Assert.AreEqual(AddressableCatalogSetup.RemoteSharedGroup,
            AddressableCatalogSetup.UiGroupForPath(AddressableCatalogSetup.ShaderFolder + "/CardPackFoilCrimp.shader"));
        Assert.AreEqual(AddressableCatalogSetup.RemoteUiAtlasGroup,
            AddressableCatalogSetup.UiGroupForPath(AddressableCatalogSetup.CardFolder + "/CardShopItem"));
        Assert.AreEqual(AddressableCatalogSetup.RemoteUiAtlasGroup,
            AddressableCatalogSetup.UiGroupForPath(AddressableCatalogSetup.SpriteFolder + "/Home"));
        Assert.AreEqual(AddressableCatalogSetup.RemoteUiAtlasGroup,
            AddressableCatalogSetup.UiGroupForPath(AddressableCatalogSetup.SpriteFolder + "/Event/LoginBonus"));
        Assert.AreEqual(AddressableCatalogSetup.RemoteAvatarAtlasGroup,
            AddressableCatalogSetup.UiGroupForPath(AddressableCatalogSetup.SpriteFolder + "/ProfileCustomization"));
        Assert.AreEqual(AddressableCatalogSetup.RemoteAvatarAtlasGroup,
            AddressableCatalogSetup.UiGroupForPath(AddressableCatalogSetup.ProfileCommonFolder + "/GUI_CommonWindowS.png"));
    }

    [TestCase("Avatars/ProfileIcon1010010_L.png", "portrait_101000")]
    [TestCase("Avatars/ProfileIcon1010011_L.png", "portrait_101001")]
    [TestCase("AvatarThumbs/ProfileIcon1010010_S.png", "thumb_101000")]
    [TestCase("Frames/ProfileFrame1030005_L.png", "border_206000")]
    [TestCase("Masks/af_1030005_Mask.png", "border_206000")]
    [TestCase("Masks/af_1030006_Mask.png", "border_206001")]
    public void PortraitLabels_UseStableIdRangesAndKeepFrameWithMask(string relativePath, string expected)
    {
        Assert.AreEqual(expected, AddressableCatalogSetup.AvatarBundleLabel(AddressableCatalogSetup.ProfileFolder + "/" + relativePath));
    }

    [Test]
    public void PortraitSources_AreIndependentEntriesOutsideAllStaticAtlases()
    {
        var settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
        var group = settings.FindGroup(AddressableCatalogSetup.RemoteAvatarSpritesGroup);
        var schema = group.GetSchema<BundledAssetGroupSchema>();
        Assert.AreEqual(BundledAssetGroupSchema.BundlePackingMode.PackTogetherByLabel, schema.BundleMode);
        Assert.AreEqual(AssetLoadMode.RequestedAssetAndDependencies, schema.AssetLoadMode);
        var atlases = AssetDatabase.LoadAssetAtPath<AtlasAddressableCatalog>(UiAtlasPrebuild.CatalogPath);
        Assert.IsFalse(atlases.Entries.Exists(e => e.assetName == "AvatarThumbs"));

        var packed = new HashSet<string>();
        foreach (var file in Directory.GetFiles(UiAtlasPrebuild.Folder, "*.spriteatlasv2"))
            packed.UnionWith(AssetDatabase.GetDependencies(file.Replace('\\', '/')));

        var catalog = AssetDatabase.LoadAssetAtPath<SpriteAddressableCatalog>(AddressableCatalogSetup.SpritePath);
        var indexed = new HashSet<string>();
        catalog.BuildMap();
        foreach (var entry in catalog.Entries)
        {
            indexed.Add(entry.reference.AssetGUID);
            if (!entry.assetName.StartsWith("a_", StringComparison.Ordinal)
                || entry.assetName.EndsWith(AvatarThumbnailBuilder.KeySuffix, StringComparison.Ordinal)) continue;
            var thumbnail = catalog.Get(entry.assetName + AvatarThumbnailBuilder.KeySuffix);
            StringAssert.StartsWith(AvatarThumbnailBuilder.ThumbFolder + "/", AssetDatabase.GUIDToAssetPath(thumbnail.AssetGUID));
            Assert.AreEqual(entry.reference.SubObjectName.Replace("_L", "_S"), thumbnail.SubObjectName);
        }
        var labels = new HashSet<string>(settings.GetLabels());
        var counts = new Dictionary<string, int>();
        foreach (var folder in new[] { "Avatars", "AvatarThumbs", "Frames", "Masks" })
        {
            var root = AddressableCatalogSetup.ProfileFolder + "/" + folder;
            var guids = AssetDatabase.FindAssets("t:Texture2D", new[] { root });
            Assert.IsNotEmpty(guids, root);
            Assert.IsNull(group.GetAssetEntry(AssetDatabase.AssetPathToGUID(root)), root);
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                Assert.AreEqual(group.Name, AddressableCatalogSetup.UiGroupForPath(path), path);
                Assert.IsTrue(indexed.Contains(guid), path);
                Assert.IsFalse(packed.Contains(path), path);
                var entry = group.GetAssetEntry(guid);
                Assert.AreEqual(path, entry.address);
                string label = AddressableCatalogSetup.AvatarBundleLabel(path);
                Assert.IsTrue(labels.Contains(label), path);
                CollectionAssert.AreEquivalent(new[] { label }, entry.labels, path);
                counts.TryGetValue(label, out int count);
                counts[label] = count + 1;
                Assert.LessOrEqual(counts[label], 10, label);
            }
        }
    }

    [Test]
    public void Groups_ExistWithExpectedPacking()
    {
        AddressableCatalogSetup.EnsureRemoteSceneGroup();
        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(false);

        AddressableAssetGroup boot = settings.FindGroup(AddressableCatalogSetup.LocalBootGroup);
        AddressableAssetGroup catalog = settings.FindGroup(AddressableCatalogSetup.RemoteCatalogGroup);
        AddressableAssetGroup shared = settings.FindGroup(AddressableCatalogSetup.RemoteSharedGroup);
        AddressableAssetGroup hall = settings.FindGroup(AddressableCatalogSetup.RemoteUiHallGroup);
        AddressableAssetGroup avatars = settings.FindGroup(AddressableCatalogSetup.RemoteAvatarAtlasGroup);
        AddressableAssetGroup uiAtlas = settings.FindGroup(AddressableCatalogSetup.RemoteUiAtlasGroup);
        AddressableAssetGroup scene = settings.FindGroup(AddressableCatalogSetup.RemoteSceneGroup);

        Assert.IsNull(boot, "Only PreInit belongs to the player; Init loads after the hot-update DLL.");
        Assert.IsNotNull(catalog);
        Assert.IsNotNull(shared);
        Assert.IsNotNull(hall);
        Assert.IsNotNull(avatars);
        Assert.IsNotNull(uiAtlas);
        Assert.IsNotNull(scene);
        Assert.AreEqual(BundledAssetGroupSchema.BundlePackingMode.PackTogether,
            catalog.GetSchema<BundledAssetGroupSchema>().BundleMode);
        Assert.AreEqual(BundledAssetGroupSchema.BundlePackingMode.PackTogether,
            shared.GetSchema<BundledAssetGroupSchema>().BundleMode);
        Assert.AreEqual(BundledAssetGroupSchema.BundlePackingMode.PackSeparately,
            hall.GetSchema<BundledAssetGroupSchema>().BundleMode);
        Assert.AreEqual(BundledAssetGroupSchema.BundlePackingMode.PackSeparately,
            scene.GetSchema<BundledAssetGroupSchema>().BundleMode);
        Assert.AreEqual(AddressableAssetSettings.kRemoteBuildPath, catalog.GetSchema<BundledAssetGroupSchema>().BuildPath.GetName(settings));
        Assert.AreEqual(AddressableAssetSettings.kRemoteLoadPath, hall.GetSchema<BundledAssetGroupSchema>().LoadPath.GetName(settings));
        Assert.AreEqual(AddressableAssetSettings.kRemoteBuildPath, scene.GetSchema<BundledAssetGroupSchema>().BuildPath.GetName(settings));
        Assert.AreEqual(AddressableAssetSettings.kRemoteLoadPath, scene.GetSchema<BundledAssetGroupSchema>().LoadPath.GetName(settings));
    }

    [Test]
    public void CatalogFolder_IsRemoteFolderEntry()
    {
        Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<UISettingsAddressableCatalog>(AddressableCatalogSetup.UISettingsPath));

        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
        AddressableAssetGroup catalog = settings.FindGroup(AddressableCatalogSetup.RemoteCatalogGroup);
        AddressableAssetEntry folder = catalog.GetAssetEntry(AssetDatabase.AssetPathToGUID(AddressableCatalogSetup.CatalogsFolder));
        Assert.IsNotNull(folder);
        Assert.IsTrue(AssetDatabase.IsValidFolder(folder.AssetPath));
        Assert.IsFalse(AddressableCatalogSetup.IsDirectEntry(catalog, AssetDatabase.AssetPathToGUID(AddressableCatalogSetup.PrefabPath)));
        Assert.IsNull(settings.FindGroup("Catalogs"));
    }

    [Test]
    public void RemoteCatalog_IsEnabled()
    {
        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
        Assert.IsTrue(settings.BuildRemoteCatalog);
        Assert.AreEqual(AddressableAssetSettings.kRemoteBuildPath, settings.RemoteCatalogBuildPath.GetName(settings));
        Assert.AreEqual(AddressableAssetSettings.kRemoteLoadPath, settings.RemoteCatalogLoadPath.GetName(settings));
        string load = settings.profileSettings.GetValueByName(settings.activeProfileId, AddressableAssetSettings.kRemoteLoadPath);
        Assert.AreNotEqual(AddressableAssetProfileSettings.undefinedEntryValue, load);
        Assert.IsFalse(string.IsNullOrEmpty(load));
    }

    [Test]
    public void SharedAndHallFolders_AreMarked()
    {
        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
        AddressableAssetGroup shared = settings.FindGroup(AddressableCatalogSetup.RemoteSharedGroup);
        AddressableAssetEntry baseUi = shared.GetAssetEntry(AssetDatabase.AssetPathToGUID(AddressableCatalogSetup.BaseUiFolder));
        AddressableAssetEntry fonts = shared.GetAssetEntry(AssetDatabase.AssetPathToGUID(AddressableCatalogSetup.FontsFolder));
        Assert.IsNotNull(baseUi);
        Assert.IsTrue(AssetDatabase.IsValidFolder(AssetDatabase.GUIDToAssetPath(baseUi.guid)));
        Assert.IsNotNull(fonts);
        Assert.IsTrue(AssetDatabase.IsValidFolder(AssetDatabase.GUIDToAssetPath(fonts.guid)));

        AddressableAssetGroup hall = settings.FindGroup(AddressableCatalogSetup.RemoteUiHallGroup);
        AddressableAssetEntry preGame = hall.GetAssetEntry(AssetDatabase.AssetPathToGUID(AddressableCatalogSetup.PreGameUiFolder));
        Assert.IsNotNull(preGame);
        Assert.IsTrue(AssetDatabase.IsValidFolder(AssetDatabase.GUIDToAssetPath(preGame.guid)));
    }

    [Test]
    public void AddToUISettingsCatalog_WritesKeyAndMarksFolder()
    {
        string path = AddressableCatalogSetup.PreGameUiSettingsPath;
        AddressableCatalogMenu.AddToUISettingsCatalog(path);

        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
        AddressableAssetGroup hall = settings.FindGroup(AddressableCatalogSetup.RemoteUiHallGroup);
        AddressableAssetEntry folder = hall.GetAssetEntry(AssetDatabase.AssetPathToGUID(AddressableCatalogSetup.PreGameUiFolder));
        Assert.IsNotNull(folder);
        Assert.AreEqual("PreGameUI", folder.address);
        Assert.IsFalse(AddressableCatalogSetup.IsDirectEntry(hall, AssetDatabase.AssetPathToGUID(path)));

        var catalog = AssetDatabase.LoadAssetAtPath<UISettingsAddressableCatalog>(AddressableCatalogSetup.UISettingsPath);
        catalog.BuildMap();
        Assert.AreEqual(AssetDatabase.AssetPathToGUID(path), catalog.Get("PreGameSceneUI").AssetGUID);
        StringAssert.Contains("PreGameSceneUI", File.ReadAllText(AddressableCatalogSetup.AddressKeysPath));
    }

    [Test]
    public void AddPrefab_WritesKeyAndPointsToHallPrefab()
    {
        AddressableCatalogMenu.AddPrefab(AddressableCatalogSetup.PreGameUiPanelPath);
        var catalog = AssetDatabase.LoadAssetAtPath<PrefabAddressableCatalog>(AddressableCatalogSetup.PrefabPath);
        catalog.BuildMap();
        Assert.AreEqual(
            AssetDatabase.AssetPathToGUID(AddressableCatalogSetup.PreGameUiPanelPath),
            catalog.Get("PreGameUIPanel").AssetGUID);
        Assert.AreEqual("PreGameUIPanel", AddressKeys.Prefab.PreGameUIPanel);
        StringAssert.Contains("PreGameUIPanel", File.ReadAllText(AddressableCatalogSetup.AddressKeysPath));
    }

    [Test]
    public void AddScene_GameScene_WritesRemoteGroupAndKey()
    {
        AddressableCatalogSetup.EnsureSceneAddressables();

        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
        AddressableAssetGroup remoteScene = settings.FindGroup(AddressableCatalogSetup.RemoteSceneGroup);
        AddressableAssetEntry gameScene = remoteScene.GetAssetEntry(
            AssetDatabase.AssetPathToGUID(AddressableCatalogSetup.GameScenePath));
        Assert.IsNotNull(gameScene);
        Assert.AreEqual("GameScene", gameScene.address);

        AddressableAssetEntry init = remoteScene.GetAssetEntry(
            AssetDatabase.AssetPathToGUID(AddressableCatalogSetup.InitScenePath));
        Assert.IsNotNull(init);
        Assert.AreEqual("Init", init.address);
        Assert.IsTrue(AddressableCatalogSetup.IsDirectEntry(
            remoteScene, AssetDatabase.AssetPathToGUID(AddressableCatalogSetup.InitScenePath)));

        var catalog = AssetDatabase.LoadAssetAtPath<SceneAddressableCatalog>(AddressableCatalogSetup.ScenePath);
        catalog.BuildMap();
        Assert.AreEqual(
            AssetDatabase.AssetPathToGUID(AddressableCatalogSetup.GameScenePath),
            catalog.Get("GameScene").AssetGUID);
        Assert.AreEqual("GameScene", AddressKeys.Scene.GameScene);
        Assert.Throws<KeyNotFoundException>(() => catalog.Get("Init"));
    }

    [Test]
    public void CatalogAssets_HaveImplicitAddressableEntries()
    {
        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
        Assert.IsNotNull(settings.FindAssetEntry(
            AssetDatabase.AssetPathToGUID(AddressableCatalogSetup.PrefabPath), true));
        Assert.IsNotNull(settings.FindAssetEntry(
            AssetDatabase.AssetPathToGUID(AddressableCatalogSetup.UISettingsPath), true));
    }
}
