using System;
using System.Linq;
using AChen.Duel.Presentation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class CardPresentationTests
{
    const string Root = "Assets/UI/Prefab/";
    static CardVisualCatalog Catalog => AssetDatabase.LoadAssetAtPath<CardVisualCatalog>(CardPresentationInstaller.CatalogPath);

    static T[] Read<T>(GameObject root) where T : Component => Resources.FindObjectsOfTypeAll<T>()
        .Where(x => x.transform == root.transform || x.transform.IsChildOf(root.transform)).ToArray();

    [Test]
    public void ExactlyOnePresetForEachContextWithSharedMaterialsAndLimitIcons()
    {
        var catalog = Catalog;
        var profiles = new SerializedObject(catalog).FindProperty("m_Profiles");
        Assert.That(profiles.arraySize, Is.EqualTo(Enum.GetValues(typeof(CardDisplayContext)).Length));
        foreach (CardDisplayContext context in Enum.GetValues(typeof(CardDisplayContext)))
            Assert.That(catalog.Profile(context).Context, Is.EqualTo(context));
        foreach (CardShaderType material in Enum.GetValues(typeof(CardShaderType)))
            Assert.That(catalog.Material((int)material), Is.Not.Null);
        for (int n = 0; n < 3; n++) Assert.That(catalog.Limit(n), Is.Not.Null);
        foreach (CardAttribute attribute in Enum.GetValues(typeof(CardAttribute)))
            if (attribute != CardAttribute.None) Assert.That(catalog.Attribute(attribute), Is.Not.Null);
    }

    [Test]
    public void DetailAndZoomCarryTheActualArtAcrossContexts()
    {
        var entry = new CardDetailEntry("14558127", "14558128", 3);
        var zoom = new CardZoomWindowProperty(entry.Appearance);
        Assert.That(zoom.Appearance.CardId, Is.EqualTo("14558127"));
        Assert.That(zoom.Appearance.ArtId, Is.EqualTo("14558128"));
        Assert.That(zoom.Appearance.Rarity, Is.EqualTo(3));
    }

    [TestCase(CardCountMode.Hidden, 0)]
    [TestCase(CardCountMode.VersionOwned, 2)]
    [TestCase(CardCountMode.TotalOwned, 3)]
    [TestCase(CardCountMode.Reward, 4)]
    public void CountsKeepTheirMeaningAcrossScreens(CardCountMode mode, int expected)
    {
        var profile = new CardDisplayProfile { Count = mode };
        Assert.That(profile.Quantity(2, 3, 4), Is.EqualTo(expected));
    }

    [TestCase("Hall/Deck/DeckCardCell", typeof(DeckCardView), "m_Art")]
    [TestCase("Hall/Deck/DeckPlacedCardCell", typeof(DeckCardView), "m_Art")]
    [TestCase("Hall/Deck/DeckEditWindow", typeof(DeckCardView), "m_Art")]
    [TestCase("Hall/Shop/CardInUI", typeof(CardInUI), "m_RawCard")]
    [TestCase("Hall/Shop/CardDetailOverlay", typeof(CardDetailView), "m_RawCard")]
    [TestCase("Battle/BattleHudPanel", typeof(CardDetailView), "m_RawCard")]
    [TestCase("Battle/BattleSelectionItem", typeof(BattleSelectionItem), "m_art")]
    [TestCase("Battle/BattleCardRow", typeof(BattleCardRow), "m_art")]
    [TestCase("Hall/Shop/ShopWindows", typeof(CardWorkshopDetail), "m_Card")]
    [TestCase("Hall/Workshop/CardWorkshopItem", typeof(CardWorkshopItem), "m_Card")]
    [TestCase("Hall/Workshop/CardWorkshopDetail", typeof(CardWorkshopDetail), "m_Card")]
    [TestCase("Hall/Activities/ActivityRewardItem", typeof(ActivityRewardItem), "m_Card")]
    [TestCase("Hall/PreGameUI/Meau/GiftWindow/GiftApplyRowPrefab", typeof(GiftRewardItem), "m_ImgCard")]
    public void EachCardSurfaceUsesOneUvTransformAndTheSharedCatalog(string path, Type owner, string imageField)
    {
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(Root + path + ".prefab");
        var views = Read<MonoBehaviour>(root).Where(view => view.GetType() == owner).ToArray();
        Assert.That(views, Is.Not.Empty);
        foreach (var view in views)
        {
            var so = new SerializedObject(view);
            Assert.That(so.FindProperty("m_CardVisuals").objectReferenceValue, Is.EqualTo(Catalog));
            var image = (RawImage)so.FindProperty(imageField).objectReferenceValue;
            Assert.That(image, Is.Not.Null);
            var effect = Read<CardAtlasUvEffect>(image.gameObject).Single(x => x.gameObject == image.gameObject);
            Assert.That(Ref(effect, "m_image"), Is.EqualTo(image));
            if (view is CardDetailView) Assert.That(Ref(view, "m_BtnCard"), Is.Not.Null);
        }
    }

    static Object Ref(Object host, string field) => new SerializedObject(host).FindProperty(field).objectReferenceValue;

    [Test]
    public void DrawAndZoomReferenceTheSameAuthoredStageAndCard()
    {
        var stage = Read<CardPickStage>(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Card/CardPickStage.prefab")).Single();
        var zoom = Read<CardZoomWindow>(AssetDatabase.LoadAssetAtPath<GameObject>(Root + "Hall/Shop/CardZoomWindow.prefab")).Single();
        var draw = Read<CardPickWindow>(AssetDatabase.LoadAssetAtPath<GameObject>(Root + "Hall/Shop/CardPickWindow.prefab")).Single();
        Assert.That(Ref(draw, "m_Stage"), Is.EqualTo(stage));
        Assert.That(Ref(zoom, "m_StageAsset"), Is.EqualTo(stage));
        Assert.That(Ref(zoom, "m_CardVisuals"), Is.EqualTo(Catalog));
        var card = (CardPickView)Ref(stage.Controller, "_viewPrefab");
        Assert.That(Ref(card, "_meshEdgeRenderer"), Is.Not.Null);
        var tilt = (CardMouseTilt)Ref(card, "_cardMouseTilt");
        Assert.That(Ref(tilt, "m_cardCollider"), Is.Not.Null);
        Assert.That(Ref(tilt, "m_flip"), Is.EqualTo(Ref(card, "_cardFlip")));
    }
}
