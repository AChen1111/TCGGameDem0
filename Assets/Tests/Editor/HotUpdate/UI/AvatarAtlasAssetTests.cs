using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public sealed class AvatarAtlasAssetTests
{
    static AvatarPortraitView[] Portraits(string path)
    {
        var root = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/UI/Prefab/" + path + ".prefab");
        Assert.IsNotNull(root, path);
        var portraits = Resources.FindObjectsOfTypeAll<AvatarPortraitView>()
            .Where(x => x.transform.IsChildOf(root.transform)).ToArray();
        Assert.IsNotEmpty(portraits, path);
        return portraits;
    }

    [TestCase("Hall/Profile/ProfileCosmeticRow")]
    [TestCase("Hall/Shop/AvatarShopItemPrefab")]
    [TestCase("Hall/PreGameUI/Meau/FriendWindow/FriendRowPrefab")]
    [TestCase("Hall/PreGameUI/Meau/GiftWindow/FriendApplyRowPrefab")]
    public void List_portraits_bind_an_empty_composite_and_shader(string path)
    {
        foreach (var portrait in Portraits(path))
        {
            using var fields = new SerializedObject(portrait);
            Assert.IsTrue(fields.FindProperty("m_UseThumbnail").boolValue);
            var output = fields.FindProperty("m_Composite").objectReferenceValue as RawImage;
            Assert.IsNotNull(output);
            Assert.AreSame(portrait.gameObject, output.gameObject);
            Assert.IsNull(output.texture);
            Assert.IsFalse(output.enabled);
            Assert.IsFalse(output.raycastTarget);
            Assert.IsTrue(output.maskable);
            var shader = fields.FindProperty("m_CompositeShader").objectReferenceValue as Shader;
            Assert.IsNotNull(shader);
            Assert.AreEqual("Hidden/TCG/AvatarAtlasComposite", shader.name);
        }
    }

    [TestCase("Hall/PreGameUI/PreGameUIPanel")]
    [TestCase("Hall/Profile/ProfileEditWindow")]
    [TestCase("Battle/BattleHudPanel")]
    public void Full_size_portraits_do_not_pull_default_sprites_into_the_prefab(string path)
    {
        foreach (var portrait in Portraits(path))
        {
            using var fields = new SerializedObject(portrait);
            Assert.IsFalse(fields.FindProperty("m_UseThumbnail").boolValue);
            foreach (var name in new[] { "m_ImgAvatar", "m_ImgFrame", "m_ImgMask" })
            {
                var layer = fields.FindProperty(name).objectReferenceValue as Image;
                Assert.IsNotNull(layer, name);
                Assert.IsNull(layer.sprite, name);
            }
        }
    }

    [Test]
    public void Each_portrait_key_resolves_its_own_thumbnail_sprite()
    {
        var catalog = AssetDatabase.LoadAssetAtPath<SpriteAddressableCatalog>(AddressableCatalogSetup.SpritePath);
        foreach (var entry in catalog.Entries)
        {
            string source = AssetDatabase.GUIDToAssetPath(entry.reference.AssetGUID);
            if (!source.StartsWith(AvatarThumbnailBuilder.SourceFolder + "/", StringComparison.Ordinal)) continue;
            string name = Path.GetFileNameWithoutExtension(source);
            if (name.EndsWith("_L", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 2);
            string spriteName = name + AvatarThumbnailBuilder.KeySuffix;
            var thumb = catalog.Get(entry.assetName + AvatarThumbnailBuilder.KeySuffix);
            Assert.AreEqual(AvatarThumbnailBuilder.ThumbFolder + "/" + spriteName + ".png",
                AssetDatabase.GUIDToAssetPath(thumb.AssetGUID), entry.assetName);
            Assert.AreEqual(spriteName, thumb.SubObjectName, entry.assetName);
        }
    }
}
