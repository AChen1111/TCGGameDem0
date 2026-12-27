using System;
using System.Collections.Generic;
using System.Threading;
using AChen.Events;
using AChen.Networking;
using AChen.Player;
using Cysharp.Threading.Tasks;
using Spine.Unity;
using UnityEngine;
using UnityEngine.UI;

/// <summary>商城窗口. 页签与品类一一对应, 切换页签即用同一个列表重绑该品类的商品.</summary>
public class ShopWindow : AWindowController
{
    static readonly Color s_tabNormalColor = Color.white;
    static readonly Color s_tabSelectedColor = Color.yellow;

    [SerializeField] GridListController m_ListController;
    [SerializeField] CardVisualCatalog m_CardVisuals;
    [SerializeField] CardWorkshopPanel m_Workshop;
    [SerializeField] GameObject m_RegularContent;
    [SerializeField] Button m_CloseButton;
    [SerializeField] Button[] m_ChooseButtons;
    [SerializeField] SkeletonGraphic m_TransitionSpine;

    ShopCategory[] m_Categories;
    readonly ResourceLease m_catalogLease = new(nameof(ShopWindow));
    int m_SelectedChooseIndex;
    bool m_IsSwitching;
    const int DrawCount = 5;
    bool m_IsPurchasing;
    bool m_IsShown;
    bool m_RefreshPending;
    bool m_AreItemsCurrent;
    CancellationTokenSource m_RefreshCancellation;
    GameConfigSnapshot m_ConfigSnapshot;
    bool m_RestoreSpineAfterTransition;
    bool m_SpinesHiddenForTransition;

    protected override UniTask PlayEnterTransition(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // 入场开始就恢复上次退出时隐藏的 Spine，整个渐入期间正常显示。
        RestoreSpinesAfterTransition();
        return base.PlayEnterTransition(cancellationToken);
    }

    protected override UniTask PlayExitTransition(CancellationToken cancellationToken)
    {
        HideSpinesForTransition();
        // 退出后保持隐藏，下次入场开始时恢复，避免关闭前闪现。
        return base.PlayExitTransition(cancellationToken);
    }

    void HideSpinesForTransition()
    {
        if (m_SpinesHiddenForTransition) return;
        m_SpinesHiddenForTransition = true;
        m_RestoreSpineAfterTransition = m_TransitionSpine != null && m_TransitionSpine.gameObject.activeSelf;
        // 关闭已绑定的节点，连同 Spine 的子 CanvasRenderer 和点击响应一起隐藏。
        if (m_RestoreSpineAfterTransition) m_TransitionSpine.gameObject.SetActive(false);
    }

    void RestoreSpinesAfterTransition()
    {
        if (m_RestoreSpineAfterTransition && m_TransitionSpine != null)
            m_TransitionSpine.gameObject.SetActive(true);
        m_RestoreSpineAfterTransition = false;
        m_SpinesHiddenForTransition = false;
    }

    protected override void Awake()
    {
        // 品类顺序与 m_ChooseButtons 一一对应, 新增品类在这里加一项并在预制体上加一个页签按钮.
        m_Categories = new ShopCategory[]
        {
            new CardPackShopCategory(),
            new CosmeticShopCategory("头像", ShopCatalogTypes.Avatar, AddressKeys.Prefab.AvatarShopItemRowPrefab),
            new CosmeticShopCategory("头像框", ShopCatalogTypes.AvatarFrame, AddressKeys.Prefab.AvatarShopItemRowPrefab),
            new CosmeticShopCategory("壁纸", ShopCatalogTypes.Wallpaper, AddressKeys.Prefab.WallpaperShopItemRowPrefab),
        };
        m_Workshop.Bind((message, ok) => RequestOpenWindow(AddressKeys.Prefab.ChooseWindow, new ChooseWindowProperties(message, ok, () => { })),
            message => RequestOpenWindow(AddressKeys.Prefab.UrNoticeWindow, new UrNoticeProperties(message)),
            entry => RequestOpenWindow(AddressKeys.Prefab.CardDetailOverlay, new CardDetailWindowProperty(new[] { entry }, 0)));
        m_ConfigSnapshot = GameConfigManager.Instance.Store.Snapshot;
        base.Awake();
    }

    protected override void OnOpen()
    {
        m_IsPurchasing = false;
        m_IsShown = true;
        SwitchCategory(0);
    }

    protected override void OnResume()
    {
        m_IsShown = true;
        SwitchCategory(m_SelectedChooseIndex);
    }

    protected override void OnHide()
    {
        PauseRefresh();
    }

    protected override void OnClose()
    {
        PauseRefresh();
        m_ListController.ClearList();
        m_catalogLease.Dispose();
        m_Workshop.Close();
    }

    void PauseRefresh()
    {
        m_IsShown = false;
        m_RefreshPending = false;
        m_RefreshCancellation?.Cancel();
    }

    protected override void AddListeners()
    {
        EventCenter.AddListener(GameEvent.PlayerOwnedAvatarsChanged, OnOwnedAvatarsChanged);
        EventCenter.AddListener(GameEvent.PlayerOwnedAvatarFramesChanged, OnOwnedFramesChanged);
        EventCenter.AddListener(GameEvent.PlayerOwnedWallpapersChanged, OnOwnedWallpapersChanged);
        EventCenter.AddListener(GameEvent.GameConfigChanged, OnConfigChanged);
        m_CloseButton.onClick.AddListener(UI_Close);
        for (int i = 0; i < m_ChooseButtons.Length; i++)
        {
            int index = i;
            Button button = m_ChooseButtons[i];
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => SwitchCategory(index));
        }
    }

    protected override void RemoveListeners()
    {
        EventCenter.RemoveListener(GameEvent.PlayerOwnedAvatarsChanged, OnOwnedAvatarsChanged);
        EventCenter.RemoveListener(GameEvent.PlayerOwnedAvatarFramesChanged, OnOwnedFramesChanged);
        EventCenter.RemoveListener(GameEvent.PlayerOwnedWallpapersChanged, OnOwnedWallpapersChanged);
        EventCenter.RemoveListener(GameEvent.GameConfigChanged, OnConfigChanged);
        PauseRefresh();
        m_catalogLease.Dispose();
        m_CloseButton.onClick.RemoveListener(UI_Close);
        for (int i = 0; i < m_ChooseButtons.Length; i++)
        {
            m_ChooseButtons[i].onClick.RemoveAllListeners();
        }
    }

    void OnOwnedFramesChanged(PlayerData player) => OnOwnedItemsChanged(ShopCatalogTypes.AvatarFrame, player);

    void OnOwnedAvatarsChanged(PlayerData player) => OnOwnedItemsChanged(ShopCatalogTypes.Avatar, player);

    void OnOwnedWallpapersChanged(PlayerData player) => OnOwnedItemsChanged(ShopCatalogTypes.Wallpaper, player);

    void OnOwnedItemsChanged(string catalogType, PlayerData player)
    {
        if (m_SelectedChooseIndex < m_Categories.Length && (player == null || m_Categories[m_SelectedChooseIndex].CatalogType == catalogType)) RequestRefresh();
    }

    void OnConfigChanged(GameConfigSnapshot snapshot, bool isStale)
    {
        // 只有过期状态变化时仍是同一份快照, 无需重新加载商品图片.
        if (ReferenceEquals(m_ConfigSnapshot, snapshot)) return;

        m_ConfigSnapshot = snapshot;
        RequestRefresh();
    }

    void SwitchCategory(int index)
    {
        m_SelectedChooseIndex = index;
        ApplyChooseHighlight(index);
        bool workshop = index == m_Categories.Length;
        m_TransitionSpine.gameObject.SetActive(!workshop);
        if (workshop)
        {
            PauseRefresh();
            m_ListController.ClearList();
            m_catalogLease.Dispose();
            m_RegularContent.SetActive(false);
            m_Workshop.Open(m_UIFrame.Pools);
            m_IsShown = true;
            return;
        }
        if (m_Workshop.gameObject.activeSelf) m_Workshop.Close();
        m_RegularContent.SetActive(true);
        RequestRefresh();
    }

    void RequestRefresh()
    {
        if (m_SelectedChooseIndex == m_Categories.Length) return;
        m_RefreshPending = true;
        m_AreItemsCurrent = false;
        m_RefreshCancellation?.Cancel();
        TryRefresh();
    }

    void TryRefresh()
    {
        if (!m_IsShown || !m_RefreshPending || m_IsSwitching || m_IsPurchasing) return;

        RefreshCurrentCategoryAsync().Forget();
    }

    async UniTaskVoid RefreshCurrentCategoryAsync()
    {
        m_IsSwitching = true;
        try
        {
            // 购买结果的事件早于购买 await 返回, 保留 pending 后由购买结束继续刷新.
            while (m_IsShown && m_RefreshPending && !m_IsPurchasing)
            {
                m_RefreshPending = false;
                int index = m_SelectedChooseIndex;
                ShopCategory category = m_Categories[index];
                using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy()))
                {
                    m_RefreshCancellation = cancellation;
                    try
                    {
                        if (PlayerSession.Instance.CurrentPlayer == null)
                        {
                            m_ListController.ClearList();
                            m_catalogLease.Dispose();
                            continue;
                        }
                        using var pending = new ResourceLease(nameof(ShopWindow));
                        await category.BindAsync(m_UIFrame.Pools, m_ListController, OnShopItemClicked, pending, cancellation.Token);
                        cancellation.Token.ThrowIfCancellationRequested();
                        m_catalogLease.ReplaceWith(pending);
                        m_AreItemsCurrent = true;
                        ALog.Log($"商城刷新品类成功: Index={index}, 品类={category.DisplayName}", ALogCategories.UI);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception exception)
                    {
                        ALog.LogError(
                            $"商城刷新品类失败: Index={index}, 品类={category.DisplayName}, 原因={exception.Message}",
                            ALogCategories.UI);
                    }
                    finally
                    {
                        m_RefreshCancellation = null;
                    }
                }
            }
        }
        finally
        {
            m_IsSwitching = false;
        }
    }

    void ApplyChooseHighlight(int selectedIndex)
    {
        for (int i = 0; i < m_ChooseButtons.Length; i++)
        {
            Image image = m_ChooseButtons[i].GetComponent<Image>();
            image.color = i == selectedIndex ? s_tabSelectedColor : s_tabNormalColor;
        }
    }

    void OnShopItemClicked(int index)
    {
        if (m_IsSwitching || m_IsPurchasing || !m_AreItemsCurrent) return;
        ShopCategory category = m_Categories[m_SelectedChooseIndex];
        if (category.TryGetDrawTarget(index, out ShopDrawTarget drawTarget))
        {
            if (!CardPoolAddress.IsKnownDrawPool(drawTarget.PoolKey))
            {
                ShowMessage("err.pack_pool_missing");
                return;
            }

            ALog.Log(
                $"商城抽卡预览: Id={drawTarget.Id}; Title={drawTarget.Title}; Pool={drawTarget.PoolKey}; PriceGold={drawTarget.PriceGold}; Count={DrawCount}",
                ALogCategories.UI);
            RequestOpenWindow(
                AddressKeys.Prefab.CardPreviewWindow,
                new CardPreviewWindowProperty(
                    drawTarget,
                    () => DrawPackAsync(drawTarget).Forget(),
                    null));
            return;
        }

        if (!category.TryGetPurchaseTarget(index, out ShopPurchaseTarget target))
        {
            return;
        }

        if (target.Owned)
        {
            ShowMessage("err.already_owned");
            return;
        }

        ALog.Log(
            $"商城购买确认: 品类={target.CatalogType}, Id={target.Id}, Name={target.Name}, 价格={target.PriceGold}",
            ALogCategories.UI);
        RequestOpenWindow(
            AddressKeys.Prefab.ChooseWindow,
            new ChooseWindowProperties(
                new LocalizedMessage("ui.shop.confirm_buy", new Dictionary<string, object>
                {
                    ["gold"] = target.PriceGold,
                    ["name"] = new LocalizedMessage("shop." + target.CatalogType + "." + target.Id.ToString("D2"))
                }),
                () => PurchaseAsync(target).Forget(),
                null));
    }

    async UniTaskVoid PurchaseAsync(ShopPurchaseTarget target)
    {
        if (m_IsPurchasing || !IsOpened) return;

        PlayerData player = PlayerSession.Instance.CurrentPlayer;
        if (player == null)
        {
            ShowMessage("err.purchase_failed");
            return;
        }

        if (player.Gold < target.PriceGold)
        {
            ALog.LogWarning(
                $"商城购买中止: 品类={target.CatalogType}, Id={target.Id}, Name={target.Name}, 价格={target.PriceGold}, 余额={player.Gold}, 原因=金币不足",
                ALogCategories.UI);
            ShowMessage("err.insufficient_gold");
            return;
        }

        m_IsPurchasing = true;
        await RunGuardedAsync(
            token => PlayerSession.Instance.PurchaseShopItemAsync(target.CatalogType, target.Id, token),
            $"商城购买 {target.CatalogType}/{target.Id}",
            "err.purchase_failed_retry");
        if (this == null || !IsOpened) return;

        m_IsPurchasing = false;
        TryRefresh();
    }

    async UniTaskVoid DrawPackAsync(ShopDrawTarget target)
    {
        if (m_IsPurchasing || !IsOpened) return;

        PlayerData player = PlayerSession.Instance.CurrentPlayer;
        if (player == null)
        {
            ShowMessage("err.draw_failed");
            return;
        }

        if (player.Gold < target.PriceGold)
        {
            ALog.LogWarning(
                $"商城抽卡中止: Id={target.Id}; Title={target.Title}; Pool={target.PoolKey}; 价格={target.PriceGold}; 余额={player.Gold}; 原因=金币不足",
                ALogCategories.UI);
            ShowMessage("err.insufficient_gold");
            return;
        }

        m_IsPurchasing = true;
        ALog.Log(
            $"提交抽卡. Id={target.Id}; Title={target.Title}; Pool={target.PoolKey}; PriceGold={target.PriceGold}; Count={DrawCount}",
            ALogCategories.Net);
        try
        {
            if (!PlayerSession.Instance.IsAuthenticated)
            {
                throw new BackendApiException(401, "INVALID_ACCESS_TOKEN", "登录状态已失效，请重新登录");
            }

            CardDrawResponse response = await PlayerSession.Instance.DrawCardsAsync(target.Id, target.PoolKey, DrawCount);
            ALog.Log(
                $"抽卡成功. Id={target.Id}; Pool={target.PoolKey}; Count={response.Results.Count}; Gold={response.Player.Gold}; Revision={response.Player.Revision}",
                ALogCategories.Net);
            using var draw = new ResourceLease(nameof(ShopWindow));
            List<CardPickViewData> cards = await LoadDrawCardsAsync(response.Results, draw);
            if (this == null || !IsOpened)
            {
                return;
            }

            if (cards == null)
            {
                ShowMessage("err.card_art_load_failed");
                return;
            }

            RequestOpenWindow(AddressKeys.Prefab.CardPickWindow, new CardPickWindowProperty(cards));
        }
        catch (BackendApiException exception)
        {
            ALog.LogWarning(
                $"抽卡失败. Pool={target.PoolKey}; Count={DrawCount}; Code={exception.Code}; Status={exception.StatusCode}",
                ALogCategories.Net);
            ShowMessage(exception.UserMessage);
        }
        catch (Exception exception)
        {
            ALog.LogError($"抽卡异常. Pool={target.PoolKey}; 原因={exception.Message}", ALogCategories.Net);
            ShowMessage("err.draw_failed_retry");
        }
        finally
        {
            if (this != null)
            {
                m_IsPurchasing = false;
            }
        }
    }

    async UniTask<List<CardPickViewData>> LoadDrawCardsAsync(IReadOnlyList<CardDrawResult> results, ResourceLease draw)
    {
        SceneTransitionOverlay.Show();
        try
        {
            var tasks = new UniTask<CardPickViewData>[results.Count];
            for (int i = 0; i < results.Count; i++)
            {
                tasks[i] = LoadDrawCardAsync(results[i], draw);
            }

            CardPickViewData[] cards = await UniTask.WhenAll(tasks);
            for (int i = 0; i < cards.Length; i++)
            {
                if (cards[i].cardTexture == null)
                {
                    ALog.LogWarning($"抽卡卡图缺失. CardId={results[i].CardId}; SourcePool={results[i].SourcePool}", ALogCategories.UI);
                    return null;
                }
            }

            return new List<CardPickViewData>(cards);
        }
        finally
        {
            SceneTransitionOverlay.Hide();
        }
    }

    async UniTask<CardPickViewData> LoadDrawCardAsync(CardDrawResult result, ResourceLease draw)
    {
        var appearance = new CardAppearanceKey(result.CardId, result.ArtId, result.Rarity);
        var texture = await appearance.LoadAsync(m_CardVisuals.Profile(CardDisplayContext.DrawResult), draw);
        return new CardPickViewData
        {
            cardId = result.CardId,
            artId = result.ArtId,
            cardShaderType = CardPickController.ToShaderType(result.Rarity),
            cardTexture = texture,
            overflowUr = result.UrGained
        };
    }
}
