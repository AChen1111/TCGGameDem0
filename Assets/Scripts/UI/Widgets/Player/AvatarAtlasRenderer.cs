using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>把独立头像、框及配套遮罩直接合成到指定格。页的使用期由图集缓存管理。</summary>
internal sealed class AvatarAtlasRenderer : IDisposable
{
    const int Columns = 8;
    const int CellSize = 256;
    const int Padding = 8;
    const int ContentSize = CellSize - 2 * Padding;
    const int PageSize = CellSize * Columns;
    internal const int Capacity = Columns * Columns;

    static readonly int AvatarId = Shader.PropertyToID("_Avatar");
    static readonly int FrameId = Shader.PropertyToID("_Frame");
    static readonly int MaskId = Shader.PropertyToID("_Mask");
    static readonly int CellId = Shader.PropertyToID("_Cell");
    static readonly int ScaleId = Shader.PropertyToID("_Scale");

    readonly Material m_material;
    readonly MaterialPropertyBlock m_properties = new();
    readonly CommandBuffer m_commands = new() { name = "Compose avatar atlas cell" };

    internal AvatarAtlasRenderer(Shader shader)
    {
        m_material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
    }

    internal RenderTexture CreatePage()
    {
        var page = new RenderTexture(PageSize, PageSize, 0, RenderTextureFormat.ARGB32)
        {
            name = "AvatarAtlas",
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            useMipMap = false,
            autoGenerateMips = false
        };
        page.Create();
        return page;
    }

    internal static Rect GetUv(int slot)
    {
        const float size = (float)ContentSize / PageSize;
        return new Rect((slot % Columns * CellSize + Padding) / (float)PageSize,
            (slot / Columns * CellSize + Padding) / (float)PageSize, size, size);
    }

    internal void Draw(RenderTexture page, int slot, Sprite avatar, Sprite frame, Sprite mask)
    {
        var portrait = avatar.rect.size;
        var border = frame.rect.size;
        // 头像原来使用 EnvelopeParent，框与同尺寸的遮罩使用 PreserveAspect。
        float crop = Mathf.Min(portrait.x, portrait.y);
        float fit = Mathf.Max(border.x, border.y);
        const float cellUv = (float)CellSize / PageSize;
        m_properties.SetVector(CellId, new Vector4(slot % Columns * cellUv,
            slot / Columns * cellUv, cellUv, (float)ContentSize / CellSize));
        m_properties.SetVector(ScaleId, new Vector4(crop / portrait.x, crop / portrait.y,
            fit / border.x, fit / border.y));
        m_properties.SetTexture(AvatarId, avatar.texture);
        m_properties.SetTexture(FrameId, frame.texture);
        m_properties.SetTexture(MaskId, mask.texture);
        try
        {
            // 只覆盖目标格，其他已绑定的头像必须保留。
            m_commands.SetRenderTarget(page, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store);
            m_commands.DrawProcedural(Matrix4x4.identity, m_material, 0, MeshTopology.Triangles, 6, 1, m_properties);
            Graphics.ExecuteCommandBuffer(m_commands);
        }
        finally
        {
            m_commands.Clear();
            m_properties.Clear();
        }
    }

    public void Dispose()
    {
        m_commands.Release();
        if (Application.isPlaying) UnityEngine.Object.Destroy(m_material);
        else UnityEngine.Object.DestroyImmediate(m_material);
    }
}
