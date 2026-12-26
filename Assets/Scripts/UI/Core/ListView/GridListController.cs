using System;
using System.Collections.Generic;
using LitMotion;
using SuperScrollView;
using UnityEngine;

public class GridListController : MonoBehaviour
{
    [SerializeField] private LoopListView2 loopListView;
    [SerializeField] bool stretchRowToViewport;

    private bool mIsInited;
    private int mSelectedIndex = -1;
    private int mRowCardCount = 1;
    private Action<int> mOnSelectedCallback;
    private Func<LoopListView2, int, LoopListViewItem2> mOnGetItemHandler;
    private MotionHandle m_MoveToSelectedHandle;
    private string mCurrentPrefabName;
    public int SelectedIndex => mSelectedIndex;

    // 行组件直接由预制体引用，数据加载和取消仍由所属窗口负责。
    public void InitList<TData>(UIPoolManager pools, string rowPrefabKey, List<TData> dataList,
        Action<int> onSelected = null, int selectedIndex = -1)
    {
        CancelMoveToSelected();
        if (mIsInited && mCurrentPrefabName != rowPrefabKey) ClearList();
        mCurrentPrefabName = rowPrefabKey;
        mOnSelectedCallback = onSelected;
        mSelectedIndex = selectedIndex >= 0 && selectedIndex < dataList.Count ? selectedIndex : -1;
        var data = loopListView.GetItemPrefabConfData(rowPrefabKey);
        LoopListRowFit.Measure(loopListView, data);
        mRowCardCount = data.mItemPrefab.Row.RowCardCount;
        int rowCount = (dataList.Count + mRowCardCount - 1) / mRowCardCount;

        mOnGetItemHandler = (listView, rowIndex) =>
        {
            if (rowIndex < 0 || rowIndex * mRowCardCount >= dataList.Count) return null;
            var item = listView.NewListViewItem(rowPrefabKey);
            if (stretchRowToViewport) LoopListRowFit.FitWidth(listView, item);
            ((IRowItem<TData>)item.Row).SetRowData(rowIndex, dataList, mSelectedIndex, OnCardSelected);
            return item;
        };

        if (!mIsInited)
        {
            loopListView.InitListView(pools, rowCount, OnGetItemByIndex);
            mIsInited = true;
        }
        else
        {
            loopListView.SetListItemCount(rowCount, true);
            loopListView.RefreshAllShownItem();
        }
    }

    /// <summary>选中项可能在首屏外,仅当对应行未显示时滚过去. duration 为秒,ease 用 LitMotion.Ease,默认 InOutCubic.</summary>
    public void MoveToSelectedIfHidden(float duration = 0, Ease ease = Ease.InOutCubic)
    {
        CancelMoveToSelected();
        if (!mIsInited || mSelectedIndex < 0) return;
        int selectedRow = mSelectedIndex / mRowCardCount;
        if (loopListView.GetShownItemByItemIndex(selectedRow) != null) return;

        if (duration <= 0f)
        {
            loopListView.MovePanelToItemIndexImmediately(selectedRow, 0);
            return;
        }

        // SuperScrollView 自带 duration 是线性插值,这里用 LitMotion 驱动行下标才能配 Ease.
        float from = loopListView.GetFirstShownFloatItemIndexInViewPort();
        LoopListView2 list = loopListView;
        m_MoveToSelectedHandle = LMotion.Create(from, (float)selectedRow, duration)
            .WithEase(ease)
            .Bind(index =>
            {
                if (list == null) return;
                int itemIndex = Mathf.Max(0, Mathf.FloorToInt(index));
                list.MovePanelToItemIndexImmediately(itemIndex, 0);
            })
            .AddTo(this);
    }

    public void ClearList()
    {
        CancelMoveToSelected();
        mOnSelectedCallback = null;
        mOnGetItemHandler = null;
        mSelectedIndex = -1;
        if (mIsInited) loopListView.ReleaseRows();
    }

    void CancelMoveToSelected()
    {
        m_MoveToSelectedHandle.TryCancel();
    }

    void OnDisable() => CancelMoveToSelected();

    private LoopListViewItem2 OnGetItemByIndex(LoopListView2 listView, int rowIndex)
    {
        return mOnGetItemHandler?.Invoke(listView, rowIndex);
    }

    private void OnCardSelected(int dataIndex)
    {
        bool changed = mSelectedIndex != dataIndex;
        mSelectedIndex = dataIndex;
        mOnSelectedCallback?.Invoke(dataIndex);
        if (changed)
        {
            loopListView.RefreshAllShownItem();
        }
    }

    void OnRectTransformDimensionsChange()
    {
        if (!mIsInited || !stretchRowToViewport || loopListView.ItemTotalCount == 0) return;
        LoopListRowFit.Measure(loopListView, loopListView.GetItemPrefabConfData(mCurrentPrefabName));
        loopListView.RefreshAllShownItem();
    }
}
