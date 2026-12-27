using System;
using System.IO;
using System.Linq;
using AChen.Configuration;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;

public class CardArtworkSourceTests
{
    [TestCase(GameLanguage.SimplifiedChinese, "CN", "")]
    [TestCase(GameLanguage.English, "EN", "en/")]
    public void EachPoolHasTwoScalesAndAnIndependentOriginalForEveryConfiguredArt(GameLanguage language, string locale, string pathPart)
    {
        var settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
        var catalog = AssetDatabase.LoadAssetAtPath<AtlasAddressableCatalog>(UiAtlasPrebuild.CatalogPath);
        catalog.BuildMap();
        catalog.BuildOriginalMap();
        var hd = settings.FindGroup("Remote_Card_Originals");
        var group = settings.FindGroup("Remote_Atlas_Cards_" + locale);
        foreach (var current in new[] { group, hd })
            Assert.AreEqual(BundledAssetGroupSchema.BundlePackingMode.PackSeparately,
                current.GetSchema<BundledAssetGroupSchema>().BundleMode);

        T[] Read<T>(string table) where T : new() =>
            GameConfigTables.Map<T>(BinaryTable.Decode(File.ReadAllBytes("Assets/GameConfiguration/" + table + ".bytes")));
        var sources = Read<AllCardEntry>("all-cards").Select(c => (Pool: c.SourcePool, Id: c.CardId))
            .Concat(Read<CardArtVariant>("card-art-variants").Select(c => (Pool: c.SourcePool, Id: c.ArtId))).ToArray();
        foreach (var source in sources)
        {
            var address = CardPoolAddress.OriginalAddress(language, source.Pool, source.Id);
            string guid = catalog.Original(address).AssetGUID;
            Assert.IsTrue(CardPoolAddress.TryGetBagFolder(source.Pool, out string folder));
            Assert.AreEqual($"Assets/UI/Card/{folder}/{pathPart}{source.Id}.jpg", AssetDatabase.GUIDToAssetPath(guid));
            Assert.AreEqual(address, hd.GetAssetEntry(guid).address);
        }
        foreach (var pool in sources.Select(s => s.Pool).Distinct())
        foreach (var quality in new[] { CardArtQuality.Thumbnail, CardArtQuality.Standard })
        {
            var key = CardPoolAddress.AtlasTag(language, pool, quality);
            string guid = catalog.Get(key).AssetGUID;
            Assert.AreEqual("Atlas/" + key, group.GetAssetEntry(guid).address);
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var variant = SpriteAtlasAsset.Load(path);
            Assert.IsTrue(variant.isVariant, path);
            var importer = (SpriteAtlasImporter)AssetImporter.GetAtPath(path);
            Assert.IsFalse(importer.includeInBuild, path);
            Assert.AreEqual(quality == CardArtQuality.Thumbnail ? .25f : .5f, importer.variantScale, path);
        }
    }

    [Test]
    public void StartupFiltersCardResourcesEvenThroughGuidAndLabelAliases()
    {
        var map = new ResourceLocationMap("test");
        void Add(string address, Type type)
        {
            var location = new ResourceLocationBase(address, address, "test", type);
            map.Add(address, location);
            map.Add(Guid.NewGuid().ToString("N"), location);
            map.Add("shared-label", location);
        }
        Add("Atlas/Cards_CN_Card01_Standard", typeof(UnityEngine.U2D.SpriteAtlas));
        Add("Atlas/Cards_EN_Card01_Standard", typeof(UnityEngine.U2D.SpriteAtlas));
        Add("CardArt/High/CN/Card01_14558127", typeof(Texture2D));
        Add("GameConfig/Cards", typeof(TextAsset));
        Add("cards.bundle", typeof(IAssetBundleResource));
        var assets = UpdateDetector.StartupAssets(new[] { map }, GameLanguage.SimplifiedChinese);
        CollectionAssert.AreEquivalent(new[] { "GameConfig/Cards", "Atlas/Cards_CN_Card01_Standard" },
            assets.Select(a => a.PrimaryKey));
    }

    [Test]
    public void HighResolutionLeaseCanMoveFromDetailToZoomWithoutCopyingTheTexture()
    {
        using var cache = new AddressableResourceCache();
        using var detail = new ResourceLease("详情");
        using var zoom = new ResourceLease("放大");
        var image = Texture2D.whiteTexture;
        var resource = cache.Track("direct", "test", Addressables.ResourceManager.CreateCompletedOperation(image, ""), 0);
        var art = new CardArtwork(image, resource);
        art.Retain(detail);
        art.Retain(zoom);
        double now = Time.unscaledTimeAsDouble;
        cache.Sweep(now);
        detail.Dispose();
        cache.Sweep(now + .15);
        Assert.AreSame(image, art.Texture);
        Assert.AreEqual(new Rect(0, 0, 1, 1), art.UvRect);
        Assert.AreSame(resource, cache.Assets.Single());
        zoom.Dispose();
        cache.Sweep(now + .3);
        Assert.IsEmpty(cache.Assets);
    }
}
