using UnityEngine;

/// <summary>舞台根节点保留相机、灯光和控制器的相对位置。实例化后引用指向同一套舞台。</summary>
public sealed class CardPickStage : MonoBehaviour
{
    [SerializeField] CardPickController m_Controller;
    public CardPickController Controller => m_Controller;
}
