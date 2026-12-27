using System.Linq;
using TMPro;
using UnityEngine;

namespace AChen.Duel.Presentation
{
    /// <summary>复用 DuelDeckAppearance 的 CardShuffleTop 厚度表现。</summary>
    public sealed class BattlePileView : MonoBehaviour
    {
        [SerializeField] Transform m_shuffleTop;
        [SerializeField] Renderer[] m_renderers;
        [SerializeField] TMP_Text m_count;
        [SerializeField] DuelZone m_kind;
        [SerializeField] int m_player;
        MaterialPropertyBlock m_properties;
        bool m_available, m_hovered, m_pressed;
        void Awake() { m_properties = new MaterialPropertyBlock(); m_count.gameObject.SetActive(false); }

        public ZoneRef Zone => new ZoneRef(m_kind, m_player);
        public void Refresh(DuelView view)
        {
            var zone = Zone;
            int count = view.CountInZone(zone);
            m_shuffleTop.localScale = count == 0 ? Vector3.zero : new Vector3(1f, count, 1f);
            m_count.text = count.ToString();
            SetEffectAvailable(view.AvailablePiles.Contains(zone));
        }
        public void SetEffectAvailable(bool available) { m_available = available; Apply(); }
        public void SetHovered(bool hovered) { if (m_hovered == hovered) return; m_hovered = hovered; m_count.gameObject.SetActive(hovered); Apply(); }
        public void SetPressed(bool pressed) { if (m_pressed == pressed) return; m_pressed = pressed; Apply(); }
        void Apply()
        {
            foreach (Renderer renderer in m_renderers)
            {
                renderer.GetPropertyBlock(m_properties);
                m_properties.SetFloat("_EffectAvailable", m_available ? 1f : 0f);
                m_properties.SetFloat("_Selected", m_hovered ? 1f : 0f);
                m_properties.SetFloat("_PressButton", m_pressed ? 1f : 0f);
                renderer.SetPropertyBlock(m_properties);
            }
        }
    }
}
