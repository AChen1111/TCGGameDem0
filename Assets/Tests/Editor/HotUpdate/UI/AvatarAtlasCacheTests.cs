using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

public sealed class AvatarAtlasCacheTests
{
    readonly List<GameObject> m_objects = new();
    readonly List<string> m_calls = new();
    readonly Dictionary<string, UniTaskCompletionSource<Sprite>> m_pending = new();
    AvatarAtlas m_atlas;
    Sprite m_sprite;
    double m_now;

    [SetUp]
    public void SetUp()
    {
        m_now = Time.unscaledTimeAsDouble;
        m_sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), Vector2.zero);
        m_atlas = new AvatarAtlas(AssetDatabase.LoadAssetAtPath<Shader>(
            "Assets/UI/Shader/AvatarAtlasComposite.shader"), Load);
    }

    [TearDown]
    public void TearDown()
    {
        m_atlas.Dispose();
        foreach (var pending in m_pending.Values) pending.TrySetResult(m_sprite);
        foreach (var go in m_objects) Object.DestroyImmediate(go);
        Object.DestroyImmediate(m_sprite);
        m_objects.Clear();
        m_pending.Clear();
        m_calls.Clear();
    }

    UniTask<Sprite> Load(string key, ResourceLease owner, int idleSeconds)
    {
        m_calls.Add(key);
        return m_pending.TryGetValue(key, out var source) ? source.Task : UniTask.FromResult(m_sprite);
    }

    RawImage View()
    {
        var go = new GameObject("Avatar", typeof(RectTransform), typeof(CanvasRenderer));
        m_objects.Add(go);
        return go.AddComponent<RawImage>();
    }

    AvatarAtlas.Tile Bind(RawImage view, string avatar) => m_atlas.Bind(view, (avatar, "frame", "mask"));

    [Test]
    public void SameCombinationSharesOneJobAndAReadyTileCanBeReboundImmediately()
    {
        var first = View();
        var second = View();
        var tile = Bind(first, "avatar");
        Assert.AreSame(tile, Bind(second, "avatar"));
        m_atlas.Tick(m_now);
        CollectionAssert.AreEqual(new[] { "avatar", "frame", "mask" }, m_calls);
        Assert.AreEqual(first.uvRect, second.uvRect);
        AvatarAtlas.Unbind(tile, first);
        Assert.IsNull(first.texture);
        Assert.AreSame(tile.Texture, second.texture);
        Assert.AreSame(tile, Bind(first, "avatar"));
        Assert.AreSame(tile.Texture, first.texture);
        Assert.AreEqual(Color.white, first.color);
        Assert.AreNotSame(tile, m_atlas.Bind(View(), ("avatar", "frame", "other-mask")));
    }

    [Test]
    public void LateSourceCannotOverwriteARecycledView()
    {
        var slow = m_pending["old"] = new UniTaskCompletionSource<Sprite>();
        var view = View();
        var old = Bind(view, "old");
        m_atlas.Tick(m_now);
        AvatarAtlas.Unbind(old, view);
        var current = Bind(view, "new");
        m_atlas.Tick(m_now + 1);
        Assert.IsTrue(current.Ready);
        slow.TrySetResult(m_sprite);
        m_atlas.Tick(m_now + 2);
        Assert.IsTrue(old.Retired);
        Assert.AreSame(current.Texture, view.texture);
        Assert.AreEqual(AvatarAtlasRenderer.GetUv(current.Index), view.uvRect);
    }

    [Test]
    public void PinnedSlotsSurviveOverflowAndIdlePagesAreReleasedIndependently()
    {
        var views = Enumerable.Range(0, AvatarAtlasRenderer.Capacity).Select(_ => View()).ToArray();
        var tiles = views.Select((v, i) => Bind(v, "avatar" + i)).ToArray();
        var extra = View();
        var overflow = Bind(extra, "extra");
        Assert.AreNotSame(tiles[0].Texture, overflow.Texture);
        AvatarAtlas.Unbind(tiles[7], views[7]);
        AvatarAtlas.Unbind(tiles[4], views[4]);
        var replacement = Bind(views[4], "replacement");
        Assert.IsTrue(tiles[4].Retired);
        Assert.AreEqual(tiles[4].Index, replacement.Index);
        Assert.AreSame(tiles[0].Texture, replacement.Texture);
        Assert.IsFalse(tiles[0].Retired);
        m_atlas.Tick(m_now);
        AvatarAtlas.Unbind(overflow, extra);
        m_atlas.Tick(m_now + 2);
        Assert.IsFalse(overflow.Retired);
        m_atlas.Tick(m_now + 4);
        Assert.IsTrue(overflow.Retired);
        Assert.IsTrue(overflow.Texture == null);
        Assert.IsFalse(tiles[0].Retired);
    }

    [Test]
    public void SimultaneousCompletionsRespectBothLoadAndDrawBudgets()
    {
        var keys = Enumerable.Range(0, 10).Select(i => "avatar" + i).ToArray();
        foreach (string key in keys) m_pending[key] = new UniTaskCompletionSource<Sprite>();
        var tiles = keys.Select(key => Bind(View(), key)).ToArray();
        m_atlas.Tick(m_now);
        m_atlas.Tick(m_now + 1);
        m_atlas.Tick(m_now + 2);
        Assert.AreEqual(8 * 3, m_calls.Count);
        foreach (var source in m_pending.Values) source.TrySetResult(m_sprite);
        m_atlas.Tick(m_now + 3);
        Assert.AreEqual(4, tiles.Count(t => t.Ready));
        m_atlas.Tick(m_now + 4);
        Assert.AreEqual(8, tiles.Count(t => t.Ready));
        m_atlas.Tick(m_now + 5);
        Assert.IsTrue(tiles.All(t => t.Ready));
    }

    [Test]
    public void LostTextureIsHiddenUntilItsVisibleTileIsRedrawn()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            Assert.Ignore("重建 RenderTexture 需要可用的图形设备");
        var view = View();
        var tile = Bind(view, "avatar");
        m_atlas.Tick(m_now);
        Assert.IsTrue(tile.Ready);
        tile.Texture.Release();
        var slow = m_pending["avatar"] = new UniTaskCompletionSource<Sprite>();
        m_atlas.Tick(m_now + 1);
        Assert.IsTrue(tile.Texture.IsCreated());
        Assert.IsFalse(tile.Ready);
        Assert.AreEqual(Color.clear, view.color);
        slow.TrySetResult(m_sprite);
        m_atlas.Tick(m_now + 2);
        Assert.IsTrue(tile.Ready);
        Assert.AreSame(tile.Texture, view.texture);
        Assert.AreEqual(Color.white, view.color);
    }
}
