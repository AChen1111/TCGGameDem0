using System;
using System.Collections.Generic;
using AChen.Networking;
using SuperScrollView;
using UnityEngine;

public interface IInboxRow : IRowItem
{
    void Bind(InboxItemData data, Action<InboxItemData, InboxRowAction> onAction);
}

public class InboxListController : MonoBehaviour
{
    [SerializeField] LoopListView2 loopListView;
    bool m_inited;
    List<InboxItemData> m_items;
    Action<InboxItemData, InboxRowAction> m_action;

    public void Bind(UIPoolManager pools, List<InboxItemData> items, Action<InboxItemData, InboxRowAction> onAction)
    {
        m_items = items;
        m_action = onAction;
        if (!m_inited)
        {
            LoopListRowFit.Measure(loopListView, loopListView.ItemPrefabDataList[0]);
            loopListView.InitListView(pools, items.Count, OnGetItem);
            m_inited = true;
        }
        else
        {
            loopListView.SetListItemCount(items.Count, true);
            loopListView.RefreshAllShownItem();
        }
    }

    public void ClearList()
    {
        if (m_inited) loopListView.ReleaseRows();
        m_items = null;
        m_action = null;
    }

    LoopListViewItem2 OnGetItem(LoopListView2 listView, int index)
    {
        if (index < 0 || index >= m_items.Count) return null;
        var data = m_items[index];
        var item = listView.NewListViewItem(data.IsGift
            ? AddressKeys.Prefab.GiftApplyRowPrefab : AddressKeys.Prefab.FriendApplyRowPrefab);
        LoopListRowFit.FitWidth(listView, item);
        ((IInboxRow)item.Row).Bind(data, m_action);
        return item;
    }

    void OnRectTransformDimensionsChange()
    {
        if (m_inited) loopListView.RefreshAllShownItem();
    }
}
