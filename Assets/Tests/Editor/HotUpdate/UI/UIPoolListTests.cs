using System.Collections.Generic;
using System.Linq;
using AChen.Duel.Presentation;
using NUnit.Framework;
using SuperScrollView;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class UIPoolListTests
{
    static IEnumerable<T> Components<T>(GameObject root)
    {
        var items = new SerializedObject(root).FindProperty("m_Component");
        return Enumerable.Range(0, items.arraySize)
            .Select(i => items.GetArrayElementAtIndex(i).FindPropertyRelative("component").objectReferenceValue)
            .OfType<T>().ToArray();
    }

    static IEnumerable<T> Traverse<T>(GameObject root)
    {
        foreach (var component in Components<T>(root)) yield return component;
        foreach (Transform child in root.transform)
            foreach (var component in Traverse<T>(child.gameObject)) yield return component;
    }

    [Test]
    public void FrameAndListReferencesAreSerialized()
    {
        var settings = AssetDatabase.LoadAssetAtPath<UIPoolSettings>(UIPoolSettings.AssetPath);
        settings.Validate();
        foreach (var name in new[] { "BaseUI/UIFrame", "BaseUI/UIFrameLogin", "Battle/BattleUIFrame" })
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/UI/Prefab/" + name + ".prefab");
            var frame = Components<UIFrame>(go).Single();
            Assert.AreSame(settings, new SerializedObject(frame).FindProperty("poolSettings").objectReferenceValue, name);
        }

        var screens = new Dictionary<string, string[]>
        {
            { "Hall/Deck/DeckEditWindow", new[] { "DeckCardRow" } },
            { "Hall/Profile/ProfileEditWindow", new[] { "ProfileCosmeticRow" } },
            { "Hall/Shop/ShopWindows", new[] { "CardPackRowPrefab", "AvatarShopItemRowPrefab", "WallpaperShopItemRowPrefab", "CardWorkshopRow" } },
            { "BaseUI/CardPreviewWindow", new[] { "CardPreviewRowPrefab" } },
            { "Hall/PreGameUI/Meau/FriendWindow/FriendWindow", new[] { "FriendRowPrefab" } },
            { "Hall/PreGameUI/Meau/GiftWindow/GiftWindow", new[] { "FriendApplyRowPrefab", "GiftApplyRowPrefab" } },
            { "Battle/BattleZoneWindow", new[] { "BattleCardRow" } }
        };
        foreach (var screen in screens)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/UI/Prefab/" + screen.Key + ".prefab");
            var actual = new List<string>();
            foreach (var list in Traverse<LoopListView2>(go))
            {
                Assert.AreSame(list.gameObject, list.ScrollRect.gameObject);
                foreach (var data in list.ItemPrefabDataList)
                {
                    Assert.Greater(data.mItemPrefab.Row.RowCardCount, 0);
                    Assert.AreSame(data.mItemPrefab.gameObject, ((MonoBehaviour)data.mItemPrefab.Row).gameObject);
                    actual.Add(data.mItemPrefab.name);
                }
            }
            CollectionAssert.AreEquivalent(screen.Value, actual, screen.Key);
        }
    }

    [Test]
    public void SelectionPanelReusesItsConfiguredPreviewAndClearsSelection()
    {
        var panel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/UI/Prefab/Battle/BattleSelectionPanel.prefab");
        var screen = Components<BattleSelectionPanel>(panel).Single();
        var prefab = (BattleSelectionItem)new SerializedObject(screen).FindProperty("m_itemPrefab").objectReferenceValue;
        Assert.AreEqual(UIPoolWindow.PrefabPath(prefab.name), AssetDatabase.GetAssetPath(prefab));
        var storage = new GameObject("Idle");
        var content = new GameObject("Choices", typeof(RectTransform));
        storage.SetActive(false);
        try
        {
            var settings = AssetDatabase.LoadAssetAtPath<UIPoolSettings>(UIPoolSettings.AssetPath);
            var manager = new UIPoolManager(settings, storage.transform, () => 0);
            var list = new UIPooledList<BattleSelectionItem>();
            list.Resize(manager, prefab, content.transform, 2);
            var first = list[0];
            var second = list[1];
            var selected = (GameObject)new SerializedObject(second).FindProperty("m_selected").objectReferenceValue;
            second.SetSelected(2);
            Assert.IsTrue(selected.activeSelf);
            list.Resize(manager, prefab, content.transform, 1);
            Assert.IsFalse(selected.activeSelf);
            list.Resize(manager, prefab, content.transform, 2);
            Assert.AreSame(first, list[0]);
            Assert.AreSame(second, list[1]);
            list.Clear();
            Assert.AreEqual(0, content.transform.childCount);
        }
        finally
        {
            Object.DestroyImmediate(content);
            Object.DestroyImmediate(storage);
        }
    }

    [Test]
    public void ExpandingSearchResultsRestoresUnseenRowSizesAcrossGroups()
    {
        var positions = new ItemPosMgr(300);
        positions.SetItemMaxCount(46);
        positions.SetItemSize(14, 280);
        positions.Update(true);
        positions.SetItemMaxCount(1);
        positions.Update(true);
        positions.SetItemMaxCount(46);
        Assert.AreEqual(46 * 300, positions.mTotalSize);
        Assert.AreEqual(45 * 300, positions.GetItemPos(45));
        positions.SetItemMaxCount(115);
        Assert.AreEqual(115 * 300, positions.mTotalSize);
        Assert.AreEqual(114 * 300, positions.GetItemPos(114));
    }

    [Test]
    public void LargeScrollFilterAndReopenUseOneRoundPerVisit()
    {
        var screen = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/UI/Prefab/BaseUI/CardPreviewWindow.prefab"));
        var storage = new GameObject("Idle");
        storage.SetActive(false);
        try
        {
            var settings = AssetDatabase.LoadAssetAtPath<UIPoolSettings>(UIPoolSettings.AssetPath);
            var manager = new UIPoolManager(settings, storage.transform, () => 0);
            var grid = Traverse<GridListController>(screen).Single();
            var loop = Traverse<LoopListView2>(screen).Single();
            var data = Enumerable.Range(0, 10000).Select(i => new CardInUIData(i.ToString(), "", null, i)).ToList();
            string key = AddressKeys.Prefab.CardPreviewRowPrefab;
            grid.InitList(manager, key, data);
            loop.UpdateListViewContent();
            Assert.Greater(loop.ItemList.Count, 0);
            float rowHeight = loop.ItemList[0].CachedRectTransform.rect.height;
            Assert.AreEqual(rowHeight * loop.ItemTotalCount, loop.ContainerTrans.rect.height, .1f);
            loop.ScrollRect.verticalNormalizedPosition = 0;
            loop.UpdateListViewContent();
            Assert.AreEqual(loop.ItemTotalCount - 1, loop.ItemList.Last().ItemIndex);
            for (int i = 3; i < 200; i += 3)
            {
                loop.MovePanelToItemIndexImmediately(i, 0);
                loop.UpdateListViewContent();
                Assert.AreEqual(loop.ItemList.Count, loop.ItemList.Distinct().Count());
            }
            var rows = new List<UIPoolManager.Snapshot>();
            var changes = new List<UIPoolManager.PoolEvent>();
            UIPoolManager.Snapshot Snapshot()
            {
                manager.ReadSnapshots(rows, changes);
                return rows.Single(x => x.Key == key);
            }
            Assert.AreEqual(1, Snapshot().Rounds);
            Assert.Less(Snapshot().Created, 60);
            grid.InitList(manager, key, new List<CardInUIData>());
            Assert.AreEqual(0, loop.ItemList.Count);
            grid.ClearList();
            grid.ClearList();
            Assert.AreEqual(0, Snapshot().Active);
            Assert.AreEqual(0, loop.ContainerTrans.childCount);
            grid.InitList(manager, key, data);
            loop.UpdateListViewContent();
            Assert.AreEqual(2, Snapshot().Rounds);
            Assert.Greater(Snapshot().Reused, 0);
            grid.ClearList();
        }
        finally
        {
            Object.DestroyImmediate(screen);
            Object.DestroyImmediate(storage);
        }
    }
}
