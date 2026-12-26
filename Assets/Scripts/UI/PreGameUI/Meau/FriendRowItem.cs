using System;
using System.Collections.Generic;
using AChen.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class FriendRowItem : MonoBehaviour, IRowItem<FriendSearchHitData>
{
    [SerializeField] AvatarPortraitView m_Portrait;
    [SerializeField] TMP_Text m_TxtName;
    [SerializeField] Button m_BtnAction;

    [SerializeField] TMP_Text m_ActionLabel;
    FriendSearchHitData m_Data;
    int m_index;
    Action<int> m_selected;

    public void ResetForPool()
    {
        m_Data = null;
        m_selected = null;
        m_TxtName.text = string.Empty;
        m_Portrait.ResetForPool();
    }

    public int RowCardCount => 1;

    public void SetRowData(int rowIndex, List<FriendSearchHitData> allData, int selectedIndex, Action<int> onSelected)
    {
        m_selected = onSelected;
        m_index = rowIndex;
        m_Data = allData[rowIndex];
        m_TxtName.text = m_Data.Nickname;
        ApplyAction();
        m_Portrait.SetPortrait(m_Data.AvatarId.Value, m_Data.AvatarFrameId);
    }

    void Awake()
    {
        m_BtnAction.onClick.AddListener(OnActionClick);
    }

    void OnActionClick()
    {
        if (m_Data == null || m_Data.IsPending)
        {
            return;
        }

        m_selected(m_index);
    }

    void ApplyAction()
    {
        bool waiting = m_Data.IsPending && !m_Data.IsFriend;
        m_BtnAction.interactable = !waiting;
        string key = FriendRowKeys.ActionKey(m_Data.IsFriend, m_Data.IsPending);
        TMP_Text label = m_ActionLabel;
        LocalizedText localized = label.Localized();
        if (localized != null) localized.SetKey(key);
        else label.text = LocalizationService.GetText(key);
    }
}
