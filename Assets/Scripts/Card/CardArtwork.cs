using UnityEngine;
using UnityEngine.UI;

/// <summary>卡图使用共享图集页与独立 UV 区域，尺寸仍表示原卡图尺寸。</summary>
public sealed class CardArtwork
{
    public Texture Texture { get; }
    public Rect UvRect { get; }
    public float Width { get; }
    public float Height { get; }

    readonly System.Action<ResourceLease> m_retain = delegate { };

    internal CardArtwork(Sprite sprite, AddressableResource atlas) : this(sprite)
    {
        m_retain = lease => lease.Add(atlas);
    }

    internal CardArtwork(Texture2D original, AddressableResource resource)
        : this(original, new Rect(0, 0, 1, 1), original.width, original.height)
    {
        m_retain = lease => lease.Add(resource);
    }

    // 拖拽、详情和放大窗口的显示周期可以长于原来的列表项。
    public void Retain(ResourceLease lease) => m_retain(lease);

    public CardArtwork(Sprite sprite)
    {
        Texture = sprite.texture;
        // SpriteAtlas V2 的变体仍会返回母图集的像素区域。使用实际采样坐标，
        // 避免在半尺寸和四分之一尺寸图集上误取相邻卡面。
        var uv = UnityEngine.Sprites.DataUtility.GetOuterUV(sprite);
        UvRect = Rect.MinMaxRect(uv.x, uv.y, uv.z, uv.w);
        Width = sprite.rect.width; Height = sprite.rect.height;
    }
    public CardArtwork(Texture texture, Rect uvRect, float width, float height)
    { Texture = texture; UvRect = uvRect; Width = width; Height = height; }
    public static CardArtwork FromTexture(Texture texture) =>
        new CardArtwork(texture, new Rect(0, 0, 1, 1), texture.width, texture.height);
    public void ApplyTo(RawImage image) { image.texture = Texture; image.uvRect = UvRect; }
}
