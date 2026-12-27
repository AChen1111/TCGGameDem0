using System;
using AChen.Networking;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

/// <summary>高清头像分层显示，列表只显示共享动态图集中的一个格子。</summary>
public sealed class AvatarPortraitView : MonoBehaviour
{
    [SerializeField] Image m_ImgAvatar;
    [SerializeField] Image m_ImgMask;
    [SerializeField] Image m_ImgFrame;
    [SerializeField] AspectRatioFitter m_AvatarAspect;
    [Tooltip("列表中用缩略图、框和遮罩合成一个可复用的头像格")]
    [SerializeField] bool m_UseThumbnail;
    [SerializeField] RawImage m_Composite;
    [SerializeField] Shader m_CompositeShader;

    readonly ResourceLease m_portrait = new(nameof(AvatarPortraitView));
    (string Avatar, string Frame, string Mask) m_key;
    AvatarAtlas.Tile m_tile;
    int m_version;
    bool m_bound;

    void OnEnable()
    {
        if (!m_UseThumbnail) return;
        m_Composite.onCullStateChanged.AddListener(CullChanged);
        if (m_bound) ShowTile();
    }

    void OnDisable()
    {
        if (!m_UseThumbnail) return;
        m_Composite.onCullStateChanged.RemoveListener(CullChanged);
        ReleaseTile();
    }

    void OnDestroy() => m_portrait.Dispose();

    public void SetPortrait(int avatarId, int frameId)
    {
        (string Avatar, string Frame, string Mask) key;
        try
        {
            var store = GameConfigManager.Instance.Store;
            var frame = store.AvatarFrames[frameId];
            string avatar = store.Avatars[avatarId].ResourceKey;
            key = (m_UseThumbnail ? avatar + "_S" : avatar, frame.ResourceKey, frame.MaskResourceKey);
        }
        catch (System.Collections.Generic.KeyNotFoundException e)
        {
            ResetForPool();
            ALog.LogError($"头像配置缺失：Avatar={avatarId}, Frame={frameId}，{e.Message}", ALogCategories.UI);
            return;
        }
        if (m_bound && m_key == key && (!m_UseThumbnail || m_tile is { Retired: false })) return;

        ResetForPool();
        m_key = key;
        m_bound = true;
        if (m_UseThumbnail)
        {
            // 等待合成时保持 RawImage 参与 RectMask2D 的可见性判断。
            m_Composite.color = Color.clear;
            m_Composite.enabled = true;
            if (isActiveAndEnabled) ShowTile();
        }
        else LoadFullAsync(m_version).Forget();
    }

    // 拖动期间滚动组件可以延迟归还行，离开视口时先让出图集格子。
    void CullChanged(bool culled)
    {
        if (!m_bound) return;
        if (culled) ReleaseTile();
        else ShowTile();
    }

    void ShowTile()
    {
        if (m_tile != null || m_Composite.canvasRenderer.cull) return;
        m_tile = AddressableLoader.Instance.Portraits(m_CompositeShader).Bind(m_Composite, m_key);
    }

    void ReleaseTile()
    {
        if (m_tile == null) return;
        AvatarAtlas.Unbind(m_tile, m_Composite);
        m_tile = null;
    }

    async UniTaskVoid LoadFullAsync(int version)
    {
        m_portrait.Track(this);
        var lifetime = destroyCancellationToken;
        try
        {
            var loader = AddressableLoader.Instance;
            var (avatar, frame, mask) = await UniTask.WhenAll(
                loader.LoadSprite(m_key.Avatar, m_portrait, 0),
                loader.LoadSprite(m_key.Frame, m_portrait, 0),
                loader.LoadSprite(m_key.Mask, m_portrait, 0));
            if (version != m_version || lifetime.IsCancellationRequested) return;
            Apply(avatar, frame, mask);
        }
        catch (Exception e)
        {
            if (version != m_version || lifetime.IsCancellationRequested) return;
            ResetForPool();
            ALog.LogError($"头像组合加载失败：{m_key}，{e.Message}", ALogCategories.UI);
        }
    }

    public void Apply(Sprite avatar, Sprite frame, Sprite mask)
    {
        m_ImgMask.sprite = mask;
        m_ImgAvatar.sprite = avatar;
        m_AvatarAspect.aspectRatio = avatar.rect.width / avatar.rect.height;
        m_ImgFrame.sprite = frame;
        m_ImgMask.enabled = m_ImgAvatar.enabled = m_ImgFrame.enabled = true;
    }

    public void ResetForPool()
    {
        ++m_version;
        m_bound = false;
        if (m_UseThumbnail)
        {
            ReleaseTile();
            m_Composite.enabled = false;
            return;
        }
        m_portrait.Dispose();
        m_ImgAvatar.sprite = m_ImgMask.sprite = m_ImgFrame.sprite = null;
        m_ImgMask.enabled = m_ImgAvatar.enabled = m_ImgFrame.enabled = false;
    }
}
