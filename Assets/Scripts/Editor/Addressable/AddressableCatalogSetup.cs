using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.ResourceProviders;

public static class AddressableCatalogSetup
{
    public const string CatalogsFolder = "Assets/AddressableCatalogs";
    public const string AddressKeysPath = "Assets/Scripts/Addressable/AddressKeys.cs";
    public const string SpritePath = CatalogsFolder + "/SpriteCatalog.asset";
    public const string PrefabPath = CatalogsFolder + "/PrefabCatalog.asset";
    public const string ScenePath = CatalogsFolder + "/SceneCatalog.asset";
    public const string UISettingsPath = CatalogsFolder + "/UISettingsCatalog.asset";
    public const string InitScenePath = "Assets/Scenes/Init.unity";
    public const string GameScenePath = "Assets/Scenes/GameScene.unity";
    public const string BaseUiFolder = "Assets/UI/Prefab/BaseUI";
    public const string HallFolder = "Assets/UI/Prefab/Hall";
    public const string FontsFolder = "Assets/UI/Fonts";
    public const string SpriteFolder = "Assets/UI/Sprite";
    public const string ProfileFolder = SpriteFolder + "/ProfileCustomization";
    public const string ProfileCommonFolder = ProfileFolder + "/Common";
    public const string CardFolder = "Assets/UI/Card";
    public const string ShaderFolder = "Assets/UI/Shader";
    public const string SpineRoot = "Assets/Art/Spine";
    public const string PreGameUiFolder = HallFolder + "/PreGameUI";
    public const string PreGameUiSettingsPath = PreGameUiFolder + "/PreGameSceneUI.asset";
    public const string PreGameUiPanelPath = PreGameUiFolder + "/PreGameUIPanel.prefab";

    public const string LocalBootGroup = "Local_Boot";
    public const string RemoteCatalogGroup = "Remote_Catalog";
    public const string RemoteUiHallGroup = "Remote_UI_Hall";
    public const string RemoteSharedGroup = "Remote_Shared";
    public const string RemoteUiAtlasGroup = "Remote_Atlas_UI";
    public const string RemoteAvatarAtlasGroup = "Remote_Atlas_Avatars";
    public const string RemoteAvatarSpritesGroup = "Remote_Avatar_Sprites";
    public const string RemoteSceneGroup = "Remote_Scene";
    public const string RemoteSpineGroup = "Remote_Spine";

    // 头像本体、列表缩略图、框和遮罩按需加载，只有 Common 里的界面素材进入旧 Avatars 图集。
    internal static bool IsAvatarSource(string path) =>
        path.StartsWith(ProfileFolder + "/", System.StringComparison.Ordinal)
        && path != ProfileCommonFolder && !path.StartsWith(ProfileCommonFolder + "/", System.StringComparison.Ordinal);

    // 首次更新会下载全部包。固定 ID 区间可限制请求数，新增素材也不会让后续分组整体移动。
    public static string AvatarBundleLabel(string path)
    {
        string number = Regex.Match(Path.GetFileNameWithoutExtension(path), @"[0-9]{7}").Value;
        int index = int.Parse(number, CultureInfo.InvariantCulture) - 1;
        if (path.StartsWith(AvatarThumbnailBuilder.SourceFolder + "/", System.StringComparison.Ordinal))
            return "portrait_" + (index / 10);
        if (path.StartsWith(AvatarThumbnailBuilder.ThumbFolder + "/", System.StringComparison.Ordinal))
            return "thumb_" + (index / 10);
        // 框和同 ID 遮罩放在一起，每包至多五对。
        return "border_" + (index / 5);
    }

    public static string UiGroupForPath(string path)
    {
        path = path.Replace('\\', '/');
        if (path.Contains("/BaseUI") || path.Contains("/Fonts/") || path.Contains(FontsFolder)
            || path.Contains("/Shader/") || path.Contains(ShaderFolder))
        {
            return RemoteSharedGroup;
        }

        if (path.StartsWith(SpriteFolder, System.StringComparison.Ordinal) || path.StartsWith(CardFolder, System.StringComparison.Ordinal))
        {
            if (IsAvatarSource(path)) return RemoteAvatarSpritesGroup;
            return path.StartsWith(ProfileFolder, System.StringComparison.Ordinal) ? RemoteAvatarAtlasGroup : RemoteUiAtlasGroup;
        }

        return RemoteUiHallGroup;
    }

    public static void MarkUiArtFolders()
    {
        MarkFolderInGroup(RemoteSharedGroup, FontsFolder);
        if (AssetDatabase.IsValidFolder(ShaderFolder))
        {
            MarkFolderInGroup(RemoteSharedGroup, ShaderFolder);
        }

        if (AssetDatabase.IsValidFolder(CardFolder + "/CardShopItem"))
        {
            MarkFolderInGroup(RemoteUiAtlasGroup, CardFolder + "/CardShopItem");
        }

        if (AssetDatabase.IsValidFolder(CardFolder + "/Wallpaper"))
        {
            MarkFolderInGroup(RemoteUiAtlasGroup, CardFolder + "/Wallpaper");
        }

        // 卡牌由语言图集提供，不再注册独立 jpg 文件夹。

        if (!AssetDatabase.IsValidFolder(SpriteFolder))
        {
            return;
        }

        string[] children = AssetDatabase.GetSubFolders(SpriteFolder);
        for (int i = 0; i < children.Length; i++)
        {
            string child = children[i].Replace('\\', '/');
            MarkFolderInGroup(UiGroupForPath(child), child, "Sprite/" + Path.GetFileName(child));
        }
    }

    public static void MarkFolderInGroup(string groupName, string folderPath)
    {
        MarkFolderInGroup(groupName, folderPath, null);
    }

    public static void MarkFolderInGroup(string groupName, string folderPath, string address)
    {
        folderPath = folderPath.Replace('\\', '/').TrimEnd('/');
        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
        if (folderPath == ProfileFolder || folderPath.StartsWith(ProfileFolder + "/", System.StringComparison.Ordinal))
        {
            // 移除旧的目录条目，防止菜单操作把散图重新装进一个包。
            settings.RemoveAssetEntry(AssetDatabase.AssetPathToGUID(folderPath));
            foreach (string child in AssetDatabase.GetSubFolders(folderPath))
                settings.RemoveAssetEntry(AssetDatabase.AssetPathToGUID(child));
            var sources = EnsureAvatarSourcesGroup(settings);
            var common = settings.FindGroup(RemoteAvatarAtlasGroup);
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { folderPath }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                MarkAddressable(settings, IsAvatarSource(path) ? sources : common, path, path);
            }
            return;
        }

        AddressableAssetGroup group = settings.FindGroup(groupName);
        string[] childGuids = AssetDatabase.FindAssets("", new[] { folderPath });
        for (int i = 0; i < childGuids.Length; i++)
        {
            string childPath = AssetDatabase.GUIDToAssetPath(childGuids[i]);
            if (childPath.Replace('\\', '/') == folderPath)
            {
                continue;
            }

            settings.RemoveAssetEntry(childGuids[i]);
        }

        AddressableAssetEntry entry = MarkAddressable(settings, group, folderPath,
            string.IsNullOrEmpty(address) ? Path.GetFileName(folderPath) : address);
        entry.IsFolder = true;
    }

    const string AutoGeneratedStart = "//--tag:auto-generated";
    const string AutoGeneratedEnd = "//--tag:auto-generated-end";

    public static void SyncAddressKeys()
    {
        var sb = new StringBuilder();
        WriteNested(sb, "Prefab", AssetDatabase.LoadAssetAtPath<PrefabAddressableCatalog>(PrefabPath));
        WriteNested(sb, "Sprite", AssetDatabase.LoadAssetAtPath<SpriteAddressableCatalog>(SpritePath));
        WriteNested(sb, "Scene", AssetDatabase.LoadAssetAtPath<SceneAddressableCatalog>(ScenePath));
        WriteNested(sb, "UISettings", AssetDatabase.LoadAssetAtPath<UISettingsAddressableCatalog>(UISettingsPath));
        WriteNested(sb, "Atlas", AssetDatabase.LoadAssetAtPath<AtlasAddressableCatalog>(UiAtlasPrebuild.CatalogPath));
        string generated = sb.ToString();
        string existing = File.ReadAllText(AddressKeysPath);
        string text = ReplaceAutoGenerated(existing, generated);
        if (existing.Replace("\r\n", "\n") == text.Replace("\r\n", "\n"))
        {
            return;
        }

        File.WriteAllText(AddressKeysPath, text);
        AssetDatabase.ImportAsset(AddressKeysPath);
    }

    // 只替换起止标记之间的内容,其后手写方法不受影响
    static string ReplaceAutoGenerated(string existing, string generated)
    {
        int start = existing.IndexOf(AutoGeneratedStart);
        int end = existing.IndexOf(AutoGeneratedEnd);
        if (start < 0 || end <= start)
        {
            return BuildFullAddressKeys(generated);
        }

        int startLineEnd = existing.IndexOf('\n', start);
        if (startLineEnd < 0)
        {
            return BuildFullAddressKeys(generated);
        }

        return existing.Substring(0, startLineEnd + 1) + generated + existing.Substring(end);
    }

    static string BuildFullAddressKeys(string generated)
    {
        var sb = new StringBuilder();
        sb.AppendLine("public static class AddressKeys");
        sb.AppendLine("{");
        sb.AppendLine("    " + AutoGeneratedStart);
        sb.Append(generated);
        sb.AppendLine("    " + AutoGeneratedEnd);
        sb.AppendLine("    public static string GetAvatarAddress(int avatarId)");
        sb.AppendLine("    {");
        sb.AppendLine("        return $\"a_{avatarId:D2}\";");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    public static void MarkInGroup(string groupName, string path, string address)
    {
        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
        var group = groupName == RemoteAvatarSpritesGroup ? EnsureAvatarSourcesGroup(settings) : settings.FindGroup(groupName);
        MarkAddressable(settings, group, path, address);
    }

    public static void EnsureRemoteSceneGroup()
    {
        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
        AddressableAssetGroup group = settings.FindGroup(RemoteSceneGroup);
        if (group == null)
        {
            group = settings.CreateGroup(RemoteSceneGroup, false, false, true, null,
                typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
        }

        BundledAssetGroupSchema schema = group.GetSchema<BundledAssetGroupSchema>();
        schema.BuildPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteBuildPath);
        schema.LoadPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteLoadPath);
        schema.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackSeparately;
        EditorUtility.SetDirty(schema);
        EditorUtility.SetDirty(group);
        EditorUtility.SetDirty(settings);
    }

    public static void EnsureRemoteSpineGroup()
    {
        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
        EnsureRemoteGroup(settings, RemoteSpineGroup, BundledAssetGroupSchema.BundlePackingMode.PackSeparately);
    }

    internal static AddressableAssetGroup EnsureAvatarSourcesGroup(AddressableAssetSettings settings)
    {
        var group = EnsureRemoteGroup(settings, RemoteAvatarSpritesGroup, BundledAssetGroupSchema.BundlePackingMode.PackTogetherByLabel);
        group.GetSchema<BundledAssetGroupSchema>().AssetLoadMode = AssetLoadMode.RequestedAssetAndDependencies;
        return group;
    }

    static AddressableAssetGroup EnsureRemoteGroup(AddressableAssetSettings settings, string name,
        BundledAssetGroupSchema.BundlePackingMode packing)
    {
        AddressableAssetGroup group = settings.FindGroup(name);
        if (group == null)
        {
            group = settings.CreateGroup(name, false, false, true, null,
                typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
        }

        BundledAssetGroupSchema schema = group.GetSchema<BundledAssetGroupSchema>();
        schema.BuildPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteBuildPath);
        schema.LoadPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteLoadPath);
        schema.BundleMode = packing;

        ContentUpdateGroupSchema updateSchema = group.GetSchema<ContentUpdateGroupSchema>();
        updateSchema.StaticContent = false;
        EditorUtility.SetDirty(schema);
        EditorUtility.SetDirty(updateSchema);
        EditorUtility.SetDirty(group);
        EditorUtility.SetDirty(settings);
        return group;
    }

    public static void AddSpinePrefab(string prefabPath)
    {
        prefabPath = prefabPath.Replace('\\', '/');
        if (!prefabPath.StartsWith(SpineRoot + "/", System.StringComparison.Ordinal)
            || !prefabPath.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.ArgumentException("Spine 预制体必须位于 " + SpineRoot + " 下: " + prefabPath);
        }

        EnsureRemoteSpineGroup();
        string name = Path.GetFileNameWithoutExtension(prefabPath);
        MarkInGroup(RemoteSpineGroup, prefabPath, "Spine/" + name);
        AssetDatabase.SaveAssets();
    }

    public static void EnsureSceneAddressables()
    {
        EnsureRemoteSceneGroup();
        MarkInGroup(RemoteSceneGroup, InitScenePath, "Init");
        AddressableCatalogMenu.AddScene(GameScenePath);
    }

    public static bool IsDirectEntry(AddressableAssetGroup group, string guid)
    {
        foreach (AddressableAssetEntry entry in group.entries)
        {
            if (entry.guid == guid)
            {
                return true;
            }
        }

        return false;
    }

    static void WriteNested<TRef>(StringBuilder sb, string className, AddressableCatalog<TRef> catalog)
        where TRef : AssetReference
    {
        sb.AppendLine("    public static class " + className);
        sb.AppendLine("    {");
        var names = new List<string>();
        List<AddressableEntry<TRef>> entries = catalog.Entries;
        for (int i = 0; i < entries.Count; i++)
        {
            names.Add(entries[i].assetName);
        }

        names.Sort(System.StringComparer.Ordinal);
        for (int i = 0; i < names.Count; i++)
        {
            sb.AppendLine("        public static readonly string " + names[i] + " = \"" + names[i] + "\";");
        }

        sb.AppendLine("    }");
    }

    internal static AddressableAssetEntry MarkAddressable(AddressableAssetSettings settings, AddressableAssetGroup group, string path, string address)
    {
        AddressableAssetEntry entry = settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(path), group, false, false);
        entry.SetAddress(address, false);
        if (group.Name == RemoteAvatarSpritesGroup)
        {
            string label = AvatarBundleLabel(path);
            foreach (var previous in entry.labels)
                if (previous != label) entry.SetLabel(previous, false, postEvent: false);
            entry.SetLabel(label, true, force: true, postEvent: false);
        }
        return entry;
    }
}
