#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

public partial class AddressableLoader
{
    public readonly struct ResourceSnapshot
    {
        internal readonly AddressableResource Entry;
        public readonly string Name, Kind, Guid, Owners, Paths;
        public readonly bool Ready, Resident, Releasable;
        public readonly int References, Cards;
        public readonly double Remaining;
        public readonly Object[] Objects;

        internal ResourceSnapshot(AddressableResource asset)
        {
            Entry = asset;
            Name = asset.Key.Name;
            Kind = asset.Key.Type.Name;
            Guid = asset.Guid;
            References = asset.Owners.Count;
            Owners = string.Join("、", asset.Owners.GroupBy(lease => lease.Owner)
                .Select(group => group.Count() > 1 ? $"{group.Key} × {group.Count()}" : group.Key));
            Paths = string.Join("\n", asset.Owners.Select(lease => lease.Path).Where(path => path.Length > 0));
            Ready = asset.Handle.Status == AsyncOperationStatus.Succeeded;
            Resident = asset.Owners.Any(lease => lease.Resident);
            Releasable = asset.Releasable;
            Remaining = Math.Max(0, asset.IdleSince + asset.IdleSeconds - Time.unscaledTimeAsDouble);
            Cards = asset.CardCount;
            var objects = new HashSet<Object>();
            if (Ready)
            {
                objects.Add((Object)asset.Handle.Result);
                if (asset.Handle.Result is Sprite sprite) objects.Add(sprite.texture);
                foreach (var texture in asset.Pages) objects.Add(texture);
            }
            Objects = objects.ToArray();
        }

        internal ResourceSnapshot(string name, string kind, string guid, string owner, Object[] objects)
        {
            Entry = default;
            Name = name;
            Kind = kind;
            Guid = guid;
            Owners = owner;
            Paths = "";
            Ready = Resident = true;
            Releasable = false;
            References = 1;
            Cards = 0;
            Remaining = 0;
            Objects = objects;
        }

        internal ResourceSnapshot(int index, RenderTexture page, int ready, int views, double remaining)
            : this($"AvatarAtlas #{index}", $"RenderTexture · {ready}/{AvatarAtlasRenderer.Capacity} 格",
                "", nameof(AvatarPortraitView), new Object[] { page })
        {
            References = views;
            Resident = false;
            Remaining = remaining;
        }
    }

    public void ReadResources(List<ResourceSnapshot> rows)
    {
        rows.Clear();
        foreach (var asset in m_resources.Assets) rows.Add(new ResourceSnapshot(asset));
        if (m_avatarAtlas != null)
        {
            int index = 0;
            foreach (var page in m_avatarAtlas.Inspect(Time.unscaledTimeAsDouble))
                rows.Add(new ResourceSnapshot(++index, page.Page, page.Ready, page.Views, page.Remaining));
        }
        foreach (var (name, scene) in m_sceneHandles)
            if (scene.IsValid() && scene.Status == AsyncOperationStatus.Succeeded && scene.Result.Scene.isLoaded)
                rows.Add(new ResourceSnapshot(name, "Scene", m_sceneCatalog.Get(name).AssetGUID, nameof(SceneLoader), Array.Empty<Object>()));
        if (LocalizationService.IsReady)
        {
            var font = LocalizationService.CurrentFont;
            var objects = new List<Object> { font };
            for (int i = 0; i < font.atlasTextureCount; i++) objects.Add(font.atlasTextures[i]);
            rows.Add(new ResourceSnapshot(font.name, "TMP_FontAsset", UnityEditor.AssetDatabase.AssetPathToGUID(
                UnityEditor.AssetDatabase.GetAssetPath(font)), nameof(LocalizationService), objects.ToArray()));
        }
    }

    public bool ReleaseIdle(ResourceSnapshot row) => row.Releasable && m_resources.ReleaseIdle(row.Entry);
}
#endif
