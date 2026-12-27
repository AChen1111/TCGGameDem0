using System;
using System.IO;
using System.Linq;
using System.Text;
using AChen.Duel.Presentation;
using Newtonsoft.Json;
using Spine;
using Spine.Unity;
using UnityEditor;
using UnityEngine;

[Serializable]
public sealed class CardCutinSpec
{
    public string cardId;
    public string skeleton;
    public string animation = "animation";
    public string sourceFolder = "";
}

/// <summary>策划维护卡号、骨骼和动画，导出时将引用和动画边界写入对战 HUD。</summary>
public static class CardCutinCatalog
{
    const string Manifest = "GameConfig/Visuals/BattleCutins.json";
    const string HudPath = "Assets/UI/Prefab/Battle/BattleHudPanel.prefab";

    sealed class Catalog
    {
        public CardCutinSpec[] entries;
    }

    public static CardCutinSpec[] Read() =>
        JsonConvert.DeserializeObject<Catalog>(File.ReadAllText(Manifest, Encoding.UTF8)).entries;

    public static void Save(CardCutinSpec[] entries)
    {
        var catalog = new Catalog { entries = entries.OrderBy(x => x.cardId, StringComparer.Ordinal).ToArray() };
        Validate(catalog.entries);
        string json = JsonConvert.SerializeObject(catalog, Formatting.Indented).Replace("\r\n", "\n") + "\n";
        File.WriteAllText(Manifest, json, new UTF8Encoding(false));
    }

    static void Validate(CardCutinSpec[] entries)
    {
        if (entries.Select(x => x.cardId).Distinct(StringComparer.Ordinal).Count() != entries.Length)
            throw new InvalidDataException("同一张卡只能配置一次召唤演出");
        foreach (var spec in entries)
        {
            if (!File.Exists("GameConfig/Cards/" + spec.cardId + ".json"))
                throw new InvalidDataException("召唤演出引用了未知卡号 " + spec.cardId);
            if (AssetDatabase.GetMainAssetTypeAtPath(spec.skeleton) != typeof(SkeletonDataAsset))
                throw new InvalidDataException("请为 " + spec.cardId + " 指定 SkeletonDataAsset 资源");
        }
    }

    public static void Apply()
    {
        var root = PrefabUtility.LoadPrefabContents(HudPath);
        try
        {
            var cutin = EditorUtility.CollectDependencies(new UnityEngine.Object[] { root })
                .OfType<BattleCutinView>().Single();
            if (Bind(cutin)) PrefabUtility.SaveAsPrefabAsset(root, HudPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    internal static bool Bind(BattleCutinView cutin)
    {
        var specs = Read();
        Validate(specs);
        var serialized = new SerializedObject(cutin);
        var entries = serialized.FindProperty("m_entries");
        entries.arraySize = specs.Length;
        for (int index = 0; index < specs.Length; index++)
        {
            var spec = specs[index];
            var asset = AssetDatabase.LoadAssetAtPath<SkeletonDataAsset>(spec.skeleton);
            var bounds = Measure(asset, spec.animation);
            var entry = entries.GetArrayElementAtIndex(index);
            entry.FindPropertyRelative("CardId").stringValue = spec.cardId;
            entry.FindPropertyRelative("Address").stringValue = "Spine/" + spec.cardId;
            entry.FindPropertyRelative("Animation").stringValue = spec.animation;
            entry.FindPropertyRelative("SkeletonData").objectReferenceValue = asset;
            entry.FindPropertyRelative("Center").vector2Value = bounds.center;
            entry.FindPropertyRelative("Size").vector2Value = bounds.size;
        }
        return serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    static Bounds Measure(SkeletonDataAsset asset, string animation)
    {
        var data = asset.GetSkeletonData(false);
        var skeleton = new Skeleton(data);
        var state = new Spine.AnimationState(new AnimationStateData(data));
        var track = state.SetAnimation(0, animation, false);
        var bounds = new Bounds();
        bool started = false;
        float[] vertices = null;
        for (float time = 0; time <= track.Animation.Duration + .02f; time += 1f / 60)
        {
            state.Update(1f / 60);
            state.Apply(skeleton);
            skeleton.UpdateWorldTransform(Skeleton.Physics.Update);
            skeleton.GetBounds(out float x, out float y, out float width, out float height, ref vertices);
            if (width <= 0 || height <= 0) continue;
            var frame = new Bounds(new Vector3(x + width / 2, y + height / 2, 0), new Vector3(width, height, 0));
            if (started) bounds.Encapsulate(frame);
            else { bounds = frame; started = true; }
        }
        if (!started) throw new InvalidDataException("召唤动画未包含可见内容 " + asset.name + "/" + animation);
        return bounds;
    }
}
