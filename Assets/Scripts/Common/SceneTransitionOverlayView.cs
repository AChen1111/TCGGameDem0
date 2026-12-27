using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class SceneTransitionOverlayView : MonoBehaviour
{
    [SerializeField] Canvas m_canvas;
    [SerializeField] CanvasGroup m_group;
    [SerializeField] RectTransform m_background;
    [SerializeField] TMP_Text m_status;
    [SerializeField] Slider m_progress;
    [SerializeField] Button m_retry;
    [SerializeField] TMP_Text m_retryLabel;
    [SerializeField] Button m_login;
    [SerializeField] TMP_Text m_loginLabel;
    UniTaskCompletionSource<bool> m_pending;
    public CanvasGroup Group => m_group;

    void Awake()
    {
        m_canvas.renderMode = RenderMode.ScreenSpaceOverlay; m_canvas.sortingOrder = 32766;
        m_background.anchorMin = Vector2.zero; m_background.anchorMax = Vector2.one;
        m_background.offsetMin = Vector2.zero; m_background.offsetMax = Vector2.zero;
        m_retry.onClick.AddListener(() => Choose(true));
        m_login.onClick.AddListener(() => Choose(false));
        SceneTransitionOverlay.Bind(this);
        ResetStatus();
    }

    public void ResetStatus()
    {
        m_status.text = LocalizationService.GetText("ui.loading");
        m_progress.value = 0f;
    }

    public void Progress(string text, float value)
    {
        m_status.text = text;
        SetProgress(value);
        // 清除旧窗口的键盘焦点，避免提交键触发被遮挡的按钮。
        EventSystem.current.SetSelectedGameObject(null);
    }

    public void SetProgress(float value) => m_progress.value = value;

    public async UniTask<bool> WaitForChoiceAsync(string message, bool allowLogin, CancellationToken token)
    {
        m_status.text = message;
        m_retryLabel.text = LocalizationService.GetText("ui.content.retry");
        m_loginLabel.text = LocalizationService.GetText("ui.login.back_to_login");
        var retry = (RectTransform)m_retry.transform;
        var login = (RectTransform)m_login.transform;
        retry.anchoredPosition = new Vector2(allowLogin ? -login.anchoredPosition.x : 0, retry.anchoredPosition.y);
        m_pending = new UniTaskCompletionSource<bool>();
        m_retry.gameObject.SetActive(true);
        m_login.gameObject.SetActive(allowLogin);
        m_retry.interactable = m_login.interactable = true;
        m_retry.Select();
        try { return await m_pending.Task.AttachExternalCancellation(token); }
        finally
        {
            m_retry.gameObject.SetActive(false);
            m_login.gameObject.SetActive(false);
            m_pending = null;
        }
    }

    void LateUpdate()
    {
        if (!SceneTransitionOverlay.IsActivityBlocking) return;
        // 正常入场动画也可能正在淡出同一个 CanvasGroup，活动切换期间保持全屏遮挡。
        m_group.alpha = 1; m_group.blocksRaycasts = true;
        EventSystem.current.SetSelectedGameObject(m_retry.gameObject.activeSelf ? m_retry.gameObject : null);
    }

    void Choose(bool retry)
    {
        m_retry.interactable = m_login.interactable = false;
        m_pending.TrySetResult(retry);
    }
}
