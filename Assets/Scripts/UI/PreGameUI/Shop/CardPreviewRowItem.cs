using System;
using System.Collections.Generic;
using UnityEngine;

public class CardPreviewRowItem : MonoBehaviour, IRowItem<CardInUIData>
{
    [SerializeField] CardInUI[] m_Cards;

    public int RowCardCount => m_Cards.Length;

    public void ResetForPool()
    {
        foreach (var item in m_Cards) item.ResetForPool();
    }

    public void SetRowData(int rowIndex, List<CardInUIData> allData, int selectedIndex, Action<int> onSelected)
    {
        ShopItemRow.Bind(m_Cards, rowIndex, allData, onSelected, static (item, data, selected) => item.SetData(data, selected));
    }
}
