using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public sealed class CardPickWindowProperty : IWindowProperties
{
    public IReadOnlyList<CardPickViewData> Cards { get; }

    public CardPickWindowProperty(IReadOnlyList<CardPickViewData> cards)
    {
        Cards = cards ?? System.Array.Empty<CardPickViewData>();
    }
}

public class CardPickWindow : AWindowController<CardPickWindowProperty>
{
    // --tag_start: 自动生成--
    [SerializeField] Image m_ImgDim;
    [SerializeField] RawImage m_RawCardPick;
    [SerializeField] TextMeshProUGUI m_TxtNum;
    [SerializeField] Button m_BtnNext;
    // --tag_end: 自动生成--
    [SerializeField] CardPickStage m_Stage;
    [SerializeField] float _fadeDuration = 0.5f;

    readonly ResourceLease m_art = new(nameof(CardPickWindow));
    GameObject _stage;
    CardPickController _controller;
    RenderTexture _rt;
    protected override float TransitionDuration => _fadeDuration;

    protected override void AddListeners()
    {
        if (m_BtnNext != null)
        {
            m_BtnNext.onClick.AddListener(OnNextClicked);
        }
    }

    protected override void RemoveListeners()
    {
        if (m_BtnNext != null)
        {
            m_BtnNext.onClick.RemoveListener(OnNextClicked);
        }
    }

    protected override void OnOpen()
    {
        if (!TrySpawnStage())
        {
            return;
        }

        if (m_BtnNext != null)
        {
            m_BtnNext.gameObject.SetActive(true);
        }

        foreach (var card in Properties.Cards) card.cardTexture.Retain(m_art);
        _controller.Play(Properties.Cards, UI_Close);
        ALog.Log($"抽卡窗口展示. Count={Properties.Cards.Count}", ALogCategories.UI);
    }

    protected override void OnClose()
    {
        ReleaseStage();
    }

    protected override void OnDestroy()
    {
        ReleaseStage();
        base.OnDestroy();
    }

    void OnNextClicked()
    {
        _controller?.Advance();
    }

    void OnNextVisible(bool visible)
    {
        if (m_BtnNext != null)
        {
            m_BtnNext.gameObject.SetActive(visible);
        }
    }

    void OnProgressChanged(int current, int total)
    {
        if (m_TxtNum == null)
        {
            return;
        }

        bool show = current > 0 && total > 0;
        m_TxtNum.gameObject.SetActive(show);
        if (show)
        {
            m_TxtNum.Localized().SetKey("ui.common.progress", new System.Collections.Generic.Dictionary<string, object> { ["current"] = current, ["total"] = total });
        }
    }

    bool TrySpawnStage()
    {
        ReleaseStage();
        var stage = Instantiate(m_Stage);
        _stage = stage.gameObject;
        _stage.name = "CardPickStage";
        _stage.transform.position = new Vector3(0f, -500f, 0f);
        _controller = stage.Controller;
        Camera pickCamera = _controller.PickCamera;

        BindRenderTexture(pickCamera);
        Camera uiCamera = m_UIFrame != null ? m_UIFrame.UICamera : null;
        _controller.BindPointer(new CardPickScreenPointer(m_RawCardPick, uiCamera, pickCamera));
        _controller.NextVisibleChanged += OnNextVisible;
        _controller.ProgressChanged += OnProgressChanged;
        _controller.CardInspectRequested += OnCardInspectRequested;
        return true;
    }

    void OnCardInspectRequested(int index)
    {
        if (Properties == null || Properties.Cards == null)
        {
            return;
        }

        IReadOnlyList<CardPickViewData> cards = Properties.Cards;
        if (index < 0 || index >= cards.Count)
        {
            return;
        }

        var entries = new CardDetailEntry[cards.Count];
        for (int i = 0; i < cards.Count; i++)
        {
            CardPickViewData card = cards[i];
            entries[i] = new CardDetailEntry(card.cardId, card.artId, (int)card.cardShaderType);
        }

        RequestOpenWindow(
            AddressKeys.Prefab.CardDetailOverlay,
            new CardDetailWindowProperty(entries, index, OnDetailVisibleChanged));
    }

    void OnDetailVisibleChanged(bool visible)
    {
        _controller?.SetInspectEnabled(!visible);
    }

    void OnRectTransformDimensionsChange()
    {
        if (_controller == null)
        {
            return;
        }

        Camera pickCamera = _controller.PickCamera;
        if (pickCamera != null)
        {
            BindRenderTexture(pickCamera);
        }
    }

    void BindRenderTexture(Camera pickCamera)
    {
        int width = Mathf.Max(Screen.width, 1);
        int height = Mathf.Max(Screen.height, 1);
        if (_rt != null && _rt.IsCreated() && _rt.width == width && _rt.height == height)
        {
            FitPickCamera(pickCamera, width, height);
            return;
        }

        if (_rt != null)
        {
            pickCamera.targetTexture = null;
            if (m_RawCardPick != null)
            {
                m_RawCardPick.texture = null;
            }

            _rt.Release();
            Destroy(_rt);
            _rt = null;
        }

        _rt = new RenderTexture(width, height, 16, RenderTextureFormat.ARGB32)
        {
            name = "CardPickRT",
            antiAliasing = 1
        };
        _rt.Create();
        pickCamera.clearFlags = CameraClearFlags.SolidColor;
        pickCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
        pickCamera.allowHDR = false;
        pickCamera.allowMSAA = false;
        pickCamera.targetTexture = _rt;
        m_RawCardPick.texture = _rt;
        FitPickCamera(pickCamera, width, height);
        ALog.Log($"抽卡RT已绑定. Size={width}x{height}", ALogCategories.UI);
    }

    // 保证单卡翻面和五张展开都落在视锥内, 避免偏方/超宽比例裁切
    static void FitPickCamera(Camera camera, int width, int height)
    {
        const float distance = 2f;
        const float halfWidth = 1.9f;
        const float halfHeight = 1.05f;
        float aspect = Mathf.Max(width / (float)height, 0.01f);
        float fovHeight = 2f * Mathf.Atan(halfHeight / distance) * Mathf.Rad2Deg;
        float fovWidth = 2f * Mathf.Atan(halfWidth / (aspect * distance)) * Mathf.Rad2Deg;
        camera.fieldOfView = Mathf.Max(fovHeight, fovWidth);
    }

    void ReleaseStage()
    {
        m_art.Dispose();
        if (_controller != null)
        {
            _controller.NextVisibleChanged -= OnNextVisible;
            _controller.ProgressChanged -= OnProgressChanged;
            _controller.CardInspectRequested -= OnCardInspectRequested;
            _controller.BindPointer(null);
            Camera pickCamera = _controller.PickCamera;
            if (pickCamera != null)
            {
                pickCamera.targetTexture = null;
            }

            _controller.Clear();
            _controller = null;
        }

        if (_rt != null)
        {
            if (m_RawCardPick != null)
            {
                m_RawCardPick.texture = null;
            }

            _rt.Release();
            Destroy(_rt);
            _rt = null;
        }

        if (_stage != null)
        {
            Destroy(_stage);
            _stage = null;
        }
    }
}
