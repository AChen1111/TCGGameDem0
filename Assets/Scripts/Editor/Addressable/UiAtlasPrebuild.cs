// [UNITY-SKILL:SPRITEATLAS]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AChen.Configuration;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.U2D;
using UnityEditor.U2D.Sprites;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.U2D;

/// <summary>主包与 mBulid 共用图集规则。卡图按语言、来源卡池和画质分包，高清图单独加载。</summary>
public sealed class UiAtlasPrebuild : IPreprocessBuildWithReport
{
    public const string Folder = "Assets/UI/Atlases";
    public const string CatalogPath = "Assets/AddressableCatalogs/AtlasCatalog.asset";
    public int callbackOrder => -100;
    public void OnPreprocessBuild(BuildReport report) => Prepare();

    public static void Prepare()
    {
        EnsurePacking();
        var paths = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/UI" })
            .Select(AssetDatabase.GUIDToAssetPath).Where(p => !p.StartsWith(Folder + "/", StringComparison.Ordinal)).ToArray();
        // 先排除单图，避免列表缩略图和高清资源被 UI 图集再次收集。
        var avatarSources = paths.Where(AddressableCatalogSetup.IsAvatarSource).ToArray();
        var sprites = paths.Except(avatarSources).Where(p => !p.Contains("/CardBag")).SelectMany(AssetDatabase.LoadAllAssetsAtPath)
            .OfType<Sprite>().ToArray();
        var profileCommon = sprites.Where(s => AssetDatabase.GetAssetPath(s)
            .StartsWith(AddressableCatalogSetup.ProfileCommonFolder + "/", StringComparison.Ordinal)).ToArray();
        var ui = sprites.Except(profileCommon).ToArray();
        var entries = new List<AddressableEntry<AssetReferenceT<SpriteAtlas>>>();
        Generate("Avatars", profileCommon, false, entries);
        Generate("UI", ui, false, entries);
        var catalog = AssetDatabase.LoadAssetAtPath<AtlasAddressableCatalog>(CatalogPath);
        if (!File.Exists(CatalogPath))
        {
            catalog = ScriptableObject.CreateInstance<AtlasAddressableCatalog>();
            AssetDatabase.CreateAsset(catalog, CatalogPath);
        }
        NormalizeSources(avatarSources, profileCommon, ui);
        BuildCardArt(catalog, entries);
    }

    static void EnsurePacking()
    {
        EditorSettings.spritePackerMode = SpritePackerMode.SpriteAtlasV2;
        if (EditorSettings.spritePackerMode != SpritePackerMode.SpriteAtlasV2)
            throw new InvalidOperationException("无法启用 SpriteAtlas V2");
        Directory.CreateDirectory(Folder);
        AssetDatabase.Refresh();
    }

    // 修改卡图时只重建卡图分组，现有头像和普通 UI 的引用、编组不变。
    public static void PrepareCardArt()
    {
        EnsurePacking();
        var catalog = AssetDatabase.LoadAssetAtPath<AtlasAddressableCatalog>(CatalogPath);
        BuildCardArt(catalog, catalog.Entries.Where(e => !e.assetName.StartsWith("Cards_", StringComparison.Ordinal)).ToList());
        AddressableCatalogSetup.SyncAddressKeys();
    }

    // 编辑器只改数值或卡文时保留现有图集，增删原画、异画或更换图源目录时同步分组。
    public static void SyncCardArtIfChanged()
    {
        var settings = AddressableAssetSettingsDefaultObject.Settings;
        var group = settings.FindGroup("Remote_Card_Originals");
        var originals = GameConfigTables.Map<AllCardEntry>(BinaryTable.Decode(
            File.ReadAllBytes("Assets/GameConfiguration/all-cards.bytes")));
        var variants = GameConfigTables.Map<CardArtVariant>(BinaryTable.Decode(
            File.ReadAllBytes("Assets/GameConfiguration/card-art-variants.bytes")));
        var keys = originals.Select(c => (Pool: c.SourcePool, Id: c.CardId))
            .Concat(variants.Select(c => (Pool: c.SourcePool, Id: c.ArtId)))
            .SelectMany(c => new[] { GameLanguage.SimplifiedChinese, GameLanguage.English }
                .Select(language => CardPoolAddress.OriginalAddress(language, c.Pool, c.Id)));
        if (!new HashSet<string>(keys, StringComparer.Ordinal).SetEquals(group.entries.Select(entry => entry.address)))
            PrepareCardArt();
    }

    static void BuildCardArt(AtlasAddressableCatalog catalog, List<AddressableEntry<AssetReferenceT<SpriteAtlas>>> entries)
    {
        // 同一原画可能曾放在多个卡包中。只读取两张配置表明确指定的图源。
        T[] Read<T>(string name) where T : new() =>
            GameConfigTables.Map<T>(BinaryTable.Decode(File.ReadAllBytes("Assets/GameConfiguration/" + name + ".bytes")));
        var sources = Read<AllCardEntry>("all-cards").Select(c => (Pool: c.SourcePool, Id: c.CardId))
            .Concat(Read<CardArtVariant>("card-art-variants").Select(c => (Pool: c.SourcePool, Id: c.ArtId)))
            .OrderBy(c => c.Pool, StringComparer.Ordinal).ThenBy(c => c.Id, StringComparer.Ordinal)
            .GroupBy(c => c.Pool).ToArray();

        var originals = new List<AddressableEntry<AssetReferenceT<Texture2D>>>();
        var settings = AddressableAssetSettingsDefaultObject.Settings;
        var hd = CardGroup(settings, "Remote_Card_Originals");
        var used = new HashSet<string>();
        foreach (GameLanguage language in new[] { GameLanguage.SimplifiedChinese, GameLanguage.English })
        {
            string prefix = language == GameLanguage.English ? "Cards_EN" : "Cards_CN";
            string suffix = language == GameLanguage.English ? "/en/" : "/";
            var group = CardGroup(settings, "Remote_Atlas_" + prefix);
            foreach (var source in sources)
            {
                if (!CardPoolAddress.TryGetBagFolder(source.Key, out string folder))
                    throw new FormatException("卡图目录未定义: " + source.Key);

                var sprites = new List<Sprite>();
                foreach (var card in source)
                {
                    string path = AddressableCatalogSetup.CardFolder + "/" + folder + suffix + card.Id + ".jpg";
                    if (!File.Exists(path)) throw new FileNotFoundException("缺少卡图: " + path);
                    ConfigureCard(path, card.Pool + "_" + card.Id);
                    sprites.Add(AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().Single());
                    string address = CardPoolAddress.OriginalAddress(language, card.Pool, card.Id);
                    var entry = AddressableCatalogSetup.MarkAddressable(settings, hd, path, address);
                    used.Add(entry.guid);
                    originals.Add(new AddressableEntry<AssetReferenceT<Texture2D>> {
                        assetName = address, reference = new AssetReferenceT<Texture2D>(entry.guid) });
                }

                // 旧版按语言生成的图集继续作为第一个来源的母图集，保留原来的 GUID。
                string masterName = source == sources[0] ? prefix : prefix + "_" + source.Key + "_Master";
                var masterPath = WriteMaster(masterName, sprites.ToArray(), true);
                var master = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(masterPath);
                foreach (var quality in new[] { CardArtQuality.Thumbnail, CardArtQuality.Standard })
                {
                    string key = CardPoolAddress.AtlasTag(language, source.Key, quality);
                    string variantPath = Folder + "/" + key + ".spriteatlasv2";
                    var variant = new SpriteAtlasAsset();
                    variant.SetIsVariant(true);
                    variant.SetMasterAtlas(master);
                    SpriteAtlasAsset.Save(variant, variantPath);
                    AssetDatabase.ImportAsset(variantPath, ImportAssetOptions.ForceSynchronousImport);
                    var importer = (SpriteAtlasImporter)AssetImporter.GetAtPath(variantPath);
                    importer.variantScale = quality == CardArtQuality.Thumbnail ? .25f : .5f;
                    importer.includeInBuild = false;
                    importer.SaveAndReimport();
                    var entry = AddressableCatalogSetup.MarkAddressable(settings, group, variantPath, "Atlas/" + key);
                    used.Add(entry.guid);
                    entries.Add(new AddressableEntry<AssetReferenceT<SpriteAtlas>> {
                        assetName = key, reference = new AssetReferenceT<SpriteAtlas>(entry.guid) });
                }
            }
            RemoveUnlisted(group);
        }
        RemoveUnlisted(hd);
        catalog.EditorSetEntries(entries);
        catalog.EditorSetOriginals(originals);
        EditorUtility.SetDirty(catalog);
        EditorUtility.SetDirty(settings);
        AddressableCatalogSetup.MarkInGroup(AddressableCatalogSetup.RemoteCatalogGroup, CatalogPath, "AtlasCatalog");
        AssetDatabase.SaveAssets();

        void RemoveUnlisted(AddressableAssetGroup group)
        {
            foreach (var stale in group.entries.Where(e => !used.Contains(e.guid)).ToArray())
                settings.RemoveAssetEntry(stale.guid);
        }
    }

    static AddressableAssetGroup CardGroup(AddressableAssetSettings settings, string name)
    {
        var group = Group(settings, name);
        var schema = group.GetSchema<BundledAssetGroupSchema>();
        schema.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackSeparately;
        schema.AssetLoadMode = AssetLoadMode.RequestedAssetAndDependencies;
        return group;
    }

    static void ConfigureCard(string path, string name)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        var existing = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().ToArray();
        if (existing.Length == 1 && existing[0].name == name && importer.spriteImportMode == SpriteImportMode.Multiple) return;
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Multiple;
        importer.mipmapEnabled = false;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.SaveAndReimport();
        var factory = new SpriteDataProviderFactories(); factory.Init();
        var provider = factory.GetSpriteEditorDataProviderFromObject(importer);
        provider.InitSpriteEditorDataProvider();
        var capability = provider.GetDataProvider<ISpriteFrameEditCapability>();
        if (capability == null || !capability.GetEditCapability().HasCapability(EEditCapability.CreateAndDeleteSprite)
            || !capability.GetEditCapability().HasCapability(EEditCapability.EditSpriteName))
            throw new InvalidOperationException("卡图导入器不支持创建与命名 Sprite: " + path);
        importer.GetSourceTextureWidthAndHeight(out int width, out int height);
        var id = GUID.Generate();
        provider.SetSpriteRects(new[] { new SpriteRect { name = name, spriteID = id,
            rect = new Rect(0, 0, width, height), alignment = SpriteAlignment.Center, pivot = new Vector2(.5f, .5f) } });
        provider.GetDataProvider<ISpriteNameFileIdDataProvider>().SetNameFileIdPairs(new[] { new SpriteNameFileIdPair(name, id) });
        provider.Apply(); importer.SaveAndReimport();
    }

    static void Generate(string name, Sprite[] sprites, bool opaque, List<AddressableEntry<AssetReferenceT<SpriteAtlas>>> entries)
    {
        string path = WriteMaster(name, sprites, opaque);
        var settings = AddressableAssetSettingsDefaultObject.Settings;
        var group = Group(settings, "Remote_Atlas_" + name);
        string guid = AssetDatabase.AssetPathToGUID(path);
        settings.CreateOrMoveEntry(guid, group).address = "Atlas/" + name;
        entries.Add(new AddressableEntry<AssetReferenceT<SpriteAtlas>> { assetName = name,
            reference = new AssetReferenceT<SpriteAtlas>(guid) });
    }

    static string WriteMaster(string name, Sprite[] sprites, bool opaque)
    {
        string path = Folder + "/" + name + ".spriteatlasv2";
        var asset = new SpriteAtlasAsset(); asset.Add(sprites.Cast<UnityEngine.Object>().ToArray());
        SpriteAtlasAsset.Save(asset, path); AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (SpriteAtlasImporter)AssetImporter.GetAtPath(path);
        importer.includeInBuild = false;
        var packing = importer.packingSettings;
        packing.enableRotation = false; packing.enableTightPacking = false; packing.padding = 4;
        importer.packingSettings = packing;
        var texture = importer.textureSettings; texture.generateMipMaps = false; texture.filterMode = FilterMode.Bilinear;
        importer.textureSettings = texture;
        importer.SetPlatformSettings(new TextureImporterPlatformSettings { name = "Standalone", overridden = true,
            maxTextureSize = 4096, format = opaque ? TextureImporterFormat.DXT1 : TextureImporterFormat.DXT5 });
        importer.SetPlatformSettings(new TextureImporterPlatformSettings { name = "Android", overridden = true,
            maxTextureSize = 4096, format = TextureImporterFormat.ASTC_4x4 });
        importer.SaveAndReimport();
        return path;
    }

    static AddressableAssetGroup Group(AddressableAssetSettings settings, string name)
    {
        var group = settings.FindGroup(name);
        if (group == null) group = settings.CreateGroup(name, false, false, true, null,
            typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
        var bundle = group.GetSchema<BundledAssetGroupSchema>();
        bundle.BuildPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteBuildPath);
        bundle.LoadPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteLoadPath);
        bundle.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackTogether;
        group.GetSchema<ContentUpdateGroupSchema>().StaticContent = false;
        EditorUtility.SetDirty(bundle); EditorUtility.SetDirty(group);
        return group;
    }

    static void NormalizeSources(string[] avatarSources, Sprite[] profileCommon, Sprite[] ui)
    {
        var settings = AddressableAssetSettingsDefaultObject.Settings;
        foreach (var group in settings.groups.Where(g => g != null).ToArray())
            foreach (var entry in group.entries.ToArray())
                if (entry.AssetPath.StartsWith("Assets/UI/Sprite/", StringComparison.Ordinal)
                    || entry.AssetPath.StartsWith("Assets/UI/Card/", StringComparison.Ordinal)) settings.RemoveAssetEntry(entry.guid);
        var sourceGroup = AddressableCatalogSetup.EnsureAvatarSourcesGroup(settings);
        foreach (string path in avatarSources)
            AddressableCatalogSetup.MarkAddressable(settings, sourceGroup, path, path);
        foreach (var pair in new[] { ("Avatars", profileCommon), ("UI", ui) })
        {
            var group = Group(settings, "Remote_Atlas_" + pair.Item1);
            foreach (string path in pair.Item2.Select(AssetDatabase.GetAssetPath).Distinct())
                settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(path), group).address = path;
        }
        // 仅保留实际使用的分组。高清卡图会在 BuildCardArt 单独归组。
        foreach (var group in settings.groups.Where(g => g != null
            && (g.Name == "Remote_Card" || g.Name == "Remote_UI_Event") && !g.entries.Any()).ToArray())
            settings.RemoveGroup(group);
        EditorUtility.SetDirty(settings);
    }
}
