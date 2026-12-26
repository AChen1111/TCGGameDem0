using SuperScrollView;
using UnityEngine;

public interface IResponsiveRow
{
    float HeightForWidth(float width);
}

static class LoopListRowFit
{
    public static void Measure(LoopListView2 list, ItemPrefabConfData data)
    {
        var rect = data.mItemPrefab.CachedRectTransform.rect;
        bool horizontal = list.ArrangeType is ListItemArrangeType.LeftToRight or ListItemArrangeType.RightToLeft;
        float size = horizontal ? rect.width : rect.height;
        if (data.mItemPrefab.Row is IResponsiveRow responsive)
            size = responsive.HeightForWidth(list.ScrollRect.viewport.rect.width);
        list.SetDefaultItemSize(size + data.mPadding);
    }

    public static void FitWidth(LoopListView2 list, LoopListViewItem2 row)
    {
        float width = list.ViewPortTrans.rect.width;
        if (width > 1f) row.CachedRectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
    }
}
