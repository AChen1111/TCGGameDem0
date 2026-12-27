using System;
using System.Collections.Generic;
using AChen.Networking;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

/// <summary>列表共用的合成头像页。持有中的格子不会被替换；依次淘汰最久未显示的组合。</summary>
internal sealed class AvatarAtlas : IDisposable
{
    const int MaxLoads = 8;
    const int DrawsPerFrame = 4;
    const double IdleSeconds = 3;

    internal sealed class Tile
    {
        internal readonly (string Avatar, string Frame, string Mask) Key;
        internal readonly RenderTexture Texture;
        internal readonly int Index;
        internal readonly HashSet<RawImage> Views = new();
        internal readonly ResourceLease Sources = new(nameof(AvatarAtlas));
        internal long LastUse;
        internal bool Ready;
        internal bool Retired;

        internal Tile((string, string, string) key, RenderTexture texture, int index)
            => (Key, Texture, Index) = (key, texture, index);

        internal void Display(RawImage image)
        {
            image.texture = Texture;
            image.uvRect = AvatarAtlasRenderer.GetUv(Index);
            image.color = Color.white;
        }
    }

    sealed class Page
    {
        internal readonly RenderTexture Texture;
        internal readonly Tile[] Slots = new Tile[AvatarAtlasRenderer.Capacity];
        internal double LastActive;
        internal Page(RenderTexture texture) => Texture = texture;
    }

    readonly AvatarAtlasRenderer m_renderer;
    readonly Func<string, ResourceLease, int, UniTask<Sprite>> m_load;
    readonly List<Page> m_pages = new();
    readonly Dictionary<(string, string, string), Tile> m_tiles = new();
    readonly Queue<Tile> m_pending = new();
    readonly Queue<(Tile Tile, Sprite Avatar, Sprite Frame, Sprite Mask)> m_ready = new();
    int m_loading;
    long m_clock;
    internal int PageCount => m_pages.Count;

#if UNITY_EDITOR
    internal IEnumerable<(RenderTexture Page, int Ready, int Views, double Remaining)> Inspect(double now)
    {
        foreach (var page in m_pages)
        {
            int ready = 0, views = 0;
            foreach (var tile in page.Slots)
            {
                if (tile == null) continue;
                views += tile.Views.Count;
                if (tile.Ready) ready++;
            }
            yield return (page.Texture, ready, views, Math.Max(0, page.LastActive + IdleSeconds - now));
        }
    }
#endif

    internal AvatarAtlas(Shader shader, Func<string, ResourceLease, int, UniTask<Sprite>> load)
    {
        m_renderer = new AvatarAtlasRenderer(shader);
        m_load = load;
    }

    internal Tile Bind(RawImage image, (string Avatar, string Frame, string Mask) key)
    {
        if (!m_tiles.TryGetValue(key, out var tile))
        {
            var (page, index) = Reserve();
            tile = new Tile(key, page.Texture, index);
            page.Slots[index] = tile;
            m_tiles.Add(key, tile);
            m_pending.Enqueue(tile);
        }
        tile.LastUse = ++m_clock;
        tile.Views.Add(image);
        if (tile.Ready) tile.Display(image);
        return tile;
    }

    internal static void Unbind(Tile tile, RawImage image)
    {
        tile.Views.Remove(image);
        image.texture = null;
        image.color = Color.clear;
    }

    (Page, int) Reserve()
    {
        // 优先复用已有页。只有所有格子都被视图持有时才需要临时的额外页。
        foreach (var page in m_pages)
        {
            int oldest = -1;
            for (int i = 0; i < page.Slots.Length; i++)
            {
                var candidate = page.Slots[i];
                if (candidate == null) return (page, i);
                if (candidate.Views.Count == 0 && (oldest < 0 || candidate.LastUse < page.Slots[oldest].LastUse))
                    oldest = i;
            }
            if (oldest >= 0)
            {
                Retire(page.Slots[oldest]);
                return (page, oldest);
            }
        }
        var next = new Page(m_renderer.CreatePage()) { LastActive = Time.unscaledTimeAsDouble };
        m_pages.Add(next);
        return (next, 0);
    }

    void Retire(Tile tile)
    {
        tile.Retired = true;
        m_tiles.Remove(tile.Key);
        tile.Sources.Dispose();
    }

    // 在主线程分帧发起资源请求与绘制，滑出列表的组合不再消耗绘制预算。
    internal void Tick(double now)
    {
        for (int p = m_pages.Count - 1; p >= 0; --p)
        {
            var page = m_pages[p];
            bool lost = !page.Texture.IsCreated();
            if (lost) page.Texture.Create();
            for (int i = 0; i < page.Slots.Length; ++i)
            {
                var tile = page.Slots[i];
                if (tile == null) continue;
                if (tile.Views.Count > 0) page.LastActive = now;
                if (!lost || !tile.Ready) continue;
                // 移动端切回前台时 RenderTexture 的内容可能已丢失。
                tile.Ready = false;
                foreach (var image in tile.Views) image.color = Color.clear;
                m_pending.Enqueue(tile);
            }
            if (now - page.LastActive >= IdleSeconds) ReleasePage(p);
        }

        int starts = 0;
        while (m_loading + m_ready.Count < MaxLoads && starts < DrawsPerFrame && m_pending.Count > 0)
        {
            var tile = m_pending.Dequeue();
            if (tile.Retired) continue;
            if (tile.Views.Count == 0) { Discard(tile); continue; }
            ++starts;
            LoadAsync(tile).Forget();
        }
        int draws = 0;
        while (m_ready.Count > 0 && draws < DrawsPerFrame)
        {
            var job = m_ready.Dequeue();
            var tile = job.Tile;
            try
            {
                if (tile.Retired) continue;
                if (tile.Views.Count == 0) { Discard(tile); continue; }
                ++draws;
                m_renderer.Draw(tile.Texture, tile.Index, job.Avatar, job.Frame, job.Mask);
                tile.Ready = true;
                foreach (var image in tile.Views) tile.Display(image);
            }
            catch (Exception e) { Failed(tile, e); }
            finally { tile.Sources.Dispose(); }
        }
    }

    async UniTaskVoid LoadAsync(Tile tile)
    {
        ++m_loading;
        var sources = tile.Sources;
        try
        {
            var (avatar, frame, mask) = await UniTask.WhenAll(
                m_load(tile.Key.Avatar, sources, 0),
                m_load(tile.Key.Frame, sources, 0),
                m_load(tile.Key.Mask, sources, 0));
            if (!tile.Retired) m_ready.Enqueue((tile, avatar, frame, mask));
        }
        catch (Exception e)
        {
            if (!tile.Retired) Failed(tile, e);
        }
        finally { --m_loading; }
    }

    void Failed(Tile tile, Exception e)
    {
        Discard(tile);
        ALog.LogError($"列表头像合成失败：{tile.Key}，{e.Message}", ALogCategories.UI);
    }

    void Discard(Tile tile)
    {
        Retire(tile);
        foreach (var page in m_pages)
            if (page.Texture == tile.Texture) page.Slots[tile.Index] = null;
    }

    void ReleasePage(int index)
    {
        var page = m_pages[index];
        m_pages.RemoveAt(index);
        foreach (var tile in page.Slots)
            if (tile != null) Retire(tile);
        page.Texture.Release();
        if (Application.isPlaying) UnityEngine.Object.Destroy(page.Texture);
        else UnityEngine.Object.DestroyImmediate(page.Texture);
    }

    public void Dispose()
    {
        while (m_pages.Count > 0) ReleasePage(m_pages.Count - 1);
        m_pending.Clear();
        m_ready.Clear();
        m_renderer.Dispose();
    }
}
