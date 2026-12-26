using System;
using System.Collections.Generic;
using AChen.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class GiftRequestRowItem : MonoBehaviour, IInboxRow
{
    [SerializeField] AvatarPortraitView m_Portrait;
    [SerializeField] TMP_Text m_TxtName;
    [SerializeField] Button m_BtnYes;
    [SerializeField] Button m_BtnNo;

    InboxItemData m_Data;
    Action<InboxItemData, InboxRowAction> m_action;

    public int RowCardCount => 1;

    public void ResetForPool()
    {
        m_Data = null;
        m_action = null;
        m_TxtName.text = string.Empty;
        m_Portrait.ResetForPool();
    }

    public void Bind(InboxItemData data, Action<InboxItemData, InboxRowAction> onAction)
    {
        m_action = onAction;
        m_Data = data;
        m_TxtName.text = m_Data.Nickname;
        m_Portrait.SetPortrait(m_Data.AvatarId.Value, m_Data.AvatarFrameId.Value);
    }

    void Awake()
    {
        m_BtnYes.onClick.AddListener(() => Invoke(InboxRowAction.Accept));
        m_BtnNo.onClick.AddListener(() => Invoke(InboxRowAction.Reject));
    }

    void Invoke(InboxRowAction action)
    {
        if (m_Data == null)
        {
            return;
        }

        m_action(m_Data, action);
    }
}
