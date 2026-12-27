using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class AvatarAtlasRendererTests
{
    readonly List<Object> m_created = new();

    Sprite Layer(int width, params Color[] colors)
    {
        var texture = new Texture2D(width, colors.Length / width, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
        };
        m_created.Add(texture);
        texture.SetPixels(colors);
        texture.Apply(false, true);
        var sprite = Sprite.Create(texture, new Rect(0, 0, width, texture.height), Vector2.one * .5f,
            100, 0, SpriteMeshType.FullRect);
        m_created.Add(sprite);
        return sprite;
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = m_created.Count - 1; i >= 0; --i) Object.DestroyImmediate(m_created[i]);
        m_created.Clear();
    }

    [Test]
    public void EachUvRectSelectsItsOwnPaddedContent()
    {
        Assert.AreEqual(64, AvatarAtlasRenderer.Capacity);
        for (int slot = 0; slot < AvatarAtlasRenderer.Capacity; ++slot)
        {
            Rect rect = AvatarAtlasRenderer.GetUv(slot);
            Assert.AreEqual(new Vector2(slot % 8 * 256 + 8, slot / 8 * 256 + 8), rect.min * 2048);
            Assert.AreEqual(new Vector2(240, 240), rect.size * 2048);
        }
    }

    [Test]
    public void CompositingKeepsOrientationTopLeftFitAndStraightAlphaAcrossSlotReuse()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            Assert.Ignore("图集像素回读需要可用的图形设备");

        var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/UI/Shader/AvatarAtlasComposite.shader");
        Assert.IsTrue(shader.isSupported);
        using var renderer = new AvatarAtlasRenderer(shader);
        var page = renderer.CreatePage();
        m_created.Add(page);
        var previous = RenderTexture.active;
        try
        {
            var avatar = Layer(2, Color.red, Color.red, Color.green, Color.green);
            var clear = Layer(1, Color.clear);
            var opaque = Layer(1, Color.white);
            renderer.Draw(page, 0, avatar, clear, opaque);
            renderer.Draw(page, 9, avatar, clear, opaque);

            // 复用第 9 格。宽框贴顶，左侧遮罩露出头像，右侧只显示半透明边框。
            var frame = Layer(2, Color.clear, new Color(0, 0, 1, .5f));
            var mask = Layer(2, Color.white, Color.clear);
            renderer.Draw(page, 9, avatar, frame, mask);
            var pixels = new Texture2D(512, 512, TextureFormat.RGBA32, false);
            m_created.Add(pixels);
            RenderTexture.active = page;
            pixels.ReadPixels(new Rect(0, 0, 512, 512), 0, 0, false);

            Assert.AreEqual(Color.red, pixels.GetPixel(64, 64));
            Assert.AreEqual(Color.green, pixels.GetPixel(64, 192));
            Assert.AreEqual(Color.green, pixels.GetPixel(255, 192));
            Assert.AreEqual(0f, pixels.GetPixel(320, 320).a);
            Assert.AreEqual(Color.green, pixels.GetPixel(320, 448));
            var blue = pixels.GetPixel(448, 448);
            Assert.AreEqual(1f, blue.b, .01f);
            Assert.AreEqual(.5f, blue.a, .01f);
        }
        finally
        {
            RenderTexture.active = previous;
            page.Release();
        }
    }
}
