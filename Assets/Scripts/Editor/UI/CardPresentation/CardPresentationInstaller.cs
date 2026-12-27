using System;
using System.IO;
using System.Linq;
using AChen.Duel.Presentation;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>仅在迁移或重新生成相关预制体后执行。已存在的展示预设由策划维护。</summary>
public static class CardPresentationInstaller
{
    public const string CatalogPath = "Assets/AddressableCatalogs/CardVisualCatalog.asset";
    const string Root = "Assets/UI/Prefab/";
    const string Stage = "Assets/Prefab/Card/CardPickStage.prefab";
    const string Card = "Assets/Prefab/Card/CardPrefab.prefab";

    [MenuItem("Tools/卡牌/同步展示资源引用")]
    public static void Apply()
    {
        var catalog = Catalog();
        Edit(Card, root =>
        {
            var tilt = All<CardMouseTilt>(root).Single();
            Ref(All<CardPickView>(root).Single(), "_meshEdgeRenderer",
                All<MeshRenderer>(root).Single(x => x.name == "Edge"));
            Ref(tilt, "m_flip", All<CardFlip>(root).Single());
            Ref(tilt, "m_cardCollider", All<BoxCollider>(root).Single());
        });
        var view = All<CardPickView>(AssetDatabase.LoadAssetAtPath<GameObject>(Card)).Single();
        Edit(Stage, root =>
        {
            var controller = All<CardPickController>(root).Single();
            Ref(controller, "_viewPrefab", view);
            Ref(Ensure<CardPickStage>(root), "m_Controller", controller);
        });
        var stage = All<CardPickStage>(AssetDatabase.LoadAssetAtPath<GameObject>(Stage)).Single();
        Edit(Root + "Hall/Shop/CardPickWindow.prefab", root =>
            Ref(All<CardPickWindow>(root).Single(), "m_Stage", stage));
        Edit(Root + "Hall/Shop/CardZoomWindow.prefab", root =>
        {
            var zoom = All<CardZoomWindow>(root).Single();
            Ref(zoom, "m_StageAsset", stage);
            Ref(zoom, "m_CardVisuals", catalog);
        });

        foreach (string path in new[]
        {
            "Hall/Deck/DeckCardCell", "Hall/Deck/DeckPlacedCardCell", "Hall/Deck/DeckEditWindow",
            "Hall/Shop/CardInUI", "Hall/Shop/CardDetailOverlay",
            "BaseUI/CardPreviewWindow", "Hall/Workshop/CardWorkshopItem", "Hall/Workshop/CardWorkshopDetail",
            "Hall/PreGameUI/Meau/GiftWindow/GiftRewardItem", "Hall/PreGameUI/Meau/GiftWindow/GiftApplyRowPrefab",
            "Hall/Activities/ActivityRewardItem", "Battle/BattleHudPanel", "Battle/BattleCardRow",
            "Battle/BattleCardView", "Battle/BattleSelectionItem"
        }) Edit(Root + path + ".prefab", root => Bind(root, catalog));
        // 商店含嵌套的工坊预制体。子视图只绑定到其源预制体，避免在外层重复生成节点和覆盖项。
        Edit(Root + "Hall/Shop/ShopWindows.prefab", root =>
        {
            Ref(All<ShopWindow>(root).Single(), "m_CardVisuals", catalog);
            foreach (var group in All<CardAtlasUvEffect>(root).GroupBy(effect => effect.gameObject))
            {
                if (!group.Any(effect => !PrefabUtility.IsAddedComponentOverride(effect))) continue;
                foreach (var extra in group.Where(effect => PrefabUtility.IsAddedComponentOverride(effect)).ToArray())
                    Object.DestroyImmediate(extra);
            }
        });
        AssetDatabase.SaveAssets();
        Debug.Log("[CardPresentationInstaller] Applied");
    }

    static void Bind(GameObject root, CardVisualCatalog catalog)
    {
        foreach (var view in All<DeckCardView>(root)) BindImage(view, catalog, "m_Art");
        foreach (var view in All<BattleCardRow>(root)) BindImage(view, catalog, "m_art");
        foreach (var view in All<BattleSelectionItem>(root)) BindImage(view, catalog, "m_art");
        foreach (var view in All<BattleCardView>(root)) Ref(view, "m_CardVisuals", catalog);
        foreach (var view in All<CardPreviewWindow>(root)) Ref(view, "m_CardVisuals", catalog);
        foreach (var view in All<CardInUI>(root)) AddLimit(view, BindImage(view, catalog, "m_RawCard"));
        foreach (var view in All<CardWorkshopItem>(root)) AddLimit(view, BindImage(view, catalog, "m_Card"));
        foreach (var view in All<CardDetailView>(root))
        {
            var image = BindImage(view, catalog, "m_RawCard");
            AddLimit(view, image);
            Ref(view, "m_BtnCard", ButtonOn(image));
        }
        foreach (var view in All<GiftRewardItem>(root))
            Ref(view, "m_Inspect", ButtonOn(BindImage(view, catalog, "m_ImgCard")));
        foreach (var view in All<ActivityRewardItem>(root)) BindActivity(view, catalog);
        foreach (var view in All<CardWorkshopDetail>(root))
        {
            var image = BindImage(view, catalog, "m_Card");
            var arrow = Child<Image>(image.transform, "NextArt");
            arrow.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/Sprite/Common/GUI_alpha_PagingWindow_Arrow.png");
            arrow.preserveAspect = true;
            var rect = arrow.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(1f, .5f);
            rect.anchoredPosition = new Vector2(32f, 0);
            rect.sizeDelta = new Vector2(44, 56);
            Ref(view, "m_NextArt", ButtonOn(arrow));
            arrow.gameObject.SetActive(false);
        }
    }

    public static void BindActivity(ActivityRewardItem view, CardVisualCatalog catalog)
    {
        var icon = (Image)new SerializedObject(view).FindProperty("m_Icon").objectReferenceValue;
        var card = Child<RawImage>(icon.transform.parent, "CardReward");
        var rect = card.rectTransform;
        rect.anchorMin = icon.rectTransform.anchorMin;
        rect.anchorMax = icon.rectTransform.anchorMax;
        rect.pivot = icon.rectTransform.pivot;
        rect.sizeDelta = new Vector2(58, 84);
        rect.anchoredPosition = icon.rectTransform.anchoredPosition + Vector2.right * (13 - 26 * rect.pivot.x);
        Ref(view, "m_Card", card);
        Ref(view, "m_Inspect", ButtonOn(BindImage(view, catalog, "m_Card")));
        card.gameObject.SetActive(false);
    }

    static RawImage BindImage(Component owner, CardVisualCatalog catalog, string field)
    {
        Ref(owner, "m_CardVisuals", catalog);
        var image = (RawImage)new SerializedObject(owner).FindProperty(field).objectReferenceValue;
        Ref(Ensure<CardAtlasUvEffect>(image.gameObject), "m_image", image);
        return image;
    }

    static void AddLimit(Component owner, RawImage image)
    {
        var icon = Child<Image>(image.transform, "CardLimit");
        icon.raycastTarget = false;
        icon.preserveAspect = true;
        var rect = icon.rectTransform;
        rect.pivot = new Vector2(0, 1);
        rect.anchorMin = new Vector2(0, .86f);
        rect.anchorMax = new Vector2(.2f, 1);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        Ref(owner, "m_LimitIcon", icon);
        icon.gameObject.SetActive(false);
    }

    static Button ButtonOn(Graphic image)
    {
        image.raycastTarget = true;
        var button = Ensure<Button>(image.gameObject);
        button.targetGraphic = image;
        button.transition = Selectable.Transition.None;
        return button;
    }

    static T Child<T>(Transform parent, string name) where T : Graphic
    {
        var child = parent.Find(name);
        if (!child)
        {
            var node = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            child = node.transform;
            child.SetParent(parent, false);
        }
        return Ensure<T>(child.gameObject);
    }

    static T Ensure<T>(GameObject go) where T : Component
    {
        var existing = All<T>(go).FirstOrDefault(item => item.gameObject == go);
        return existing ? existing : go.AddComponent<T>();
    }

    static T[] All<T>(GameObject root) where T : Component =>
        Resources.FindObjectsOfTypeAll<T>().Where(x => x.transform == root.transform || x.transform.IsChildOf(root.transform)).ToArray();

    static void Edit(string path, Action<GameObject> changes)
    {
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            changes(root);
            PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
            if (!saved) throw new IOException("卡牌展示资源绑定失败 " + path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static void Ref(Object host, string name, Object value)
    {
        var so = new SerializedObject(host);
        so.FindProperty(name).objectReferenceValue = value;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void Refs(SerializedObject target, string name, Object[] values)
    {
        var array = target.FindProperty(name);
        array.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++)
            array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }

    static CardVisualCatalog Catalog()
    {
        if (File.Exists(CatalogPath))
        {
            AddressableCatalogSetup.MarkInGroup(AddressableCatalogSetup.RemoteCatalogGroup, CatalogPath, "CardVisualCatalog");
            return AssetDatabase.LoadAssetAtPath<CardVisualCatalog>(CatalogPath);
        }
        var catalog = ScriptableObject.CreateInstance<CardVisualCatalog>();
        var so = new SerializedObject(catalog);
        Refs(so, "m_Materials", Enumerable.Range(0, 5).Select(i =>
            AssetDatabase.LoadAssetAtPath<Material>($"Assets/UI/Materials/Deck/DeckFoil{i}.mat")).ToArray());
        Refs(so, "m_Limits", Enumerable.Range(0, 3).Select(i =>
            AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/UI/Sprite/DeckEditor/GUI_T_Icon1_Limit{i:D2}.png")).ToArray());
        Refs(so, "m_Attributes", Enum.GetValues(typeof(CardAttribute)).Cast<CardAttribute>().Skip(1).Select(a =>
            AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/UI/Sprite/Card/GUI_CardAttr_{a}.png")).ToArray());
        var colors = new Color[]
        {
            Color.white, new(.82f,.68f,.22f), new(.76f,.48f,.22f), new(.32f,.45f,.78f),
            new(.55f,.28f,.62f), new(.86f,.86f,.86f), new(.12f,.12f,.14f), new(.12f,.38f,.58f),
            new(.12f,.52f,.32f), new(.66f,.24f,.48f)
        };
        var frames = so.FindProperty("m_FrameColors");
        frames.arraySize = colors.Length;
        for (int i = 0; i < colors.Length; i++) frames.GetArrayElementAtIndex(i).colorValue = colors[i];

        var profiles = so.FindProperty("m_Profiles");
        profiles.arraySize = Enum.GetValues(typeof(CardDisplayContext)).Length;
        void Profile(CardDisplayContext context, CardArtQuality quality, CardCountMode count = CardCountMode.Hidden,
            bool limit = false, bool select = false, bool dim = false, bool name = false, bool stats = false, bool version = false)
        {
            var row = profiles.GetArrayElementAtIndex((int)context);
            row.FindPropertyRelative("Context").intValue = (int)context;
            row.FindPropertyRelative("Quality").intValue = (int)quality;
            row.FindPropertyRelative("Count").intValue = (int)count;
            row.FindPropertyRelative("ShowLimit").boolValue = limit;
            row.FindPropertyRelative("ShowSelection").boolValue = select;
            row.FindPropertyRelative("DimUnavailable").boolValue = dim;
            row.FindPropertyRelative("ShowName").boolValue = name;
            row.FindPropertyRelative("ShowStats").boolValue = stats;
            row.FindPropertyRelative("ShowVersion").boolValue = version;
            row.FindPropertyRelative("AllowInspect").boolValue = true;
        }
        Profile(CardDisplayContext.ShopPreview, CardArtQuality.Thumbnail, limit: true);
        Profile(CardDisplayContext.DrawResult, CardArtQuality.Standard);
        Profile(CardDisplayContext.DeckCandidate, CardArtQuality.Thumbnail, CardCountMode.VersionOwned, true, true, true);
        Profile(CardDisplayContext.DeckEntry, CardArtQuality.Thumbnail, limit: true, select: true);
        Profile(CardDisplayContext.Craft, CardArtQuality.Thumbnail, CardCountMode.VersionOwned, true, true, name: true);
        Profile(CardDisplayContext.Dismantle, CardArtQuality.Thumbnail, CardCountMode.TotalOwned, true, true, true, true);
        Profile(CardDisplayContext.WorkshopDetail, CardArtQuality.Standard, CardCountMode.VersionOwned, true, name: true);
        Profile(CardDisplayContext.Reward, CardArtQuality.Thumbnail, CardCountMode.Reward);
        Profile(CardDisplayContext.Detail, CardArtQuality.High, limit: true, name: true, stats: true);
        Profile(CardDisplayContext.Zoom, CardArtQuality.High);
        Profile(CardDisplayContext.Battle, CardArtQuality.Standard, select: true, stats: true);
        so.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.CreateAsset(catalog, CatalogPath);
        AddressableCatalogSetup.MarkInGroup(AddressableCatalogSetup.RemoteCatalogGroup, CatalogPath, "CardVisualCatalog");
        return catalog;
    }
}
