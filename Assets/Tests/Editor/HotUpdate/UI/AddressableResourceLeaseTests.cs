using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;

public sealed class AddressableResourceLeaseTests
{
    static AddressableResource AddTexture(AddressableResourceCache cache, string key, int seconds)
    {
        var handle = Addressables.ResourceManager.CreateCompletedOperation(Texture2D.whiteTexture, string.Empty);
        return cache.Track(key, "test", handle, seconds);
    }

    [Test]
    public void SameAtlasCountsOncePerOwnerAndOnlyExpiresAfterLastRelease()
    {
        using var cache = new AddressableResourceCache();
        using var deck = new ResourceLease("组卡");
        using var detail = new ResourceLease("详情");
        var atlas = AddTexture(cache, "Cards_CN", 120);
        var sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), Vector2.zero);
        try
        {
            var artwork = new CardArtwork(sprite, atlas);
            artwork.Retain(deck);
            artwork.Retain(deck);
            artwork.Retain(detail);
            var snapshot = new AddressableLoader.ResourceSnapshot(atlas);
            Assert.AreEqual(2, snapshot.References);
            StringAssert.Contains("组卡", snapshot.Owners);
            StringAssert.Contains("详情", snapshot.Owners);
            deck.Dispose();
            deck.Dispose();
            Assert.IsFalse(cache.ReleaseIdle(atlas));
            Assert.IsFalse(atlas.Expired(double.MaxValue));
            detail.Dispose();
            cache.Sweep(atlas.IdleSince + 119);
            Assert.AreSame(atlas, cache.Assets.Single());
            cache.Sweep(atlas.IdleSince + 120);
            Assert.IsEmpty(cache.Assets);
        }
        finally
        {
            Object.DestroyImmediate(sprite);
        }
    }

    [Test]
    public void ShortLivedSpriteLeavesTheCacheOnlyAfterTheLastViewerReleasesIt()
    {
        using var cache = new AddressableResourceCache();
        using var input = new ResourceLease("合成");
        using var preview = new ResourceLease("高清预览");
        var sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), Vector2.zero);
        try
        {
            var handle = Addressables.ResourceManager.CreateCompletedOperation(sprite, string.Empty);
            var item = cache.Track("af_1030001", "test", handle, 0);
            input.Add(item);
            preview.Add(item);
            double now = Time.unscaledTimeAsDouble;
            cache.Sweep(now);
            input.Dispose();
            cache.Sweep(now + .15);
            Assert.AreSame(item, cache.Assets.Single());
            preview.Dispose();
            cache.Sweep(now + .3);
            Assert.IsEmpty(cache.Assets);
        }
        finally { Object.DestroyImmediate(sprite); }
    }

    [Test]
    public void ReplacementAndStaleReleaseCannotDropTheVisibleImage()
    {
        using var cache = new AddressableResourceCache();
        using var shown = new ResourceLease("大厅");
        using var pending = new ResourceLease("新壁纸");
        var old = AddTexture(cache, "old", 60);
        var current = AddTexture(cache, "new", 60);
        shown.Add(old);
        pending.Add(current);
        shown.ReplaceWith(pending);
        pending.Dispose();
        Assert.IsFalse(cache.ReleaseIdle(current));
        Assert.IsTrue(cache.ReleaseIdle(old));
        var replacement = AddTexture(cache, "old", 60);
        Assert.IsFalse(cache.ReleaseIdle(old));
        Assert.IsTrue(cache.ReleaseIdle(replacement));
        shown.Dispose();
        Assert.IsTrue(current.Releasable);
        shown.Add(current);
        Assert.IsFalse(cache.ReleaseIdle(current));
        Assert.AreSame(current, cache.Assets.Single());
    }
}
