using System.Collections.Generic;
using UnityEngine;

namespace AChen.Duel.Presentation
{
    public sealed class BattleChainView : MonoBehaviour
    {
        sealed class Entry { public long Chain; public int Number, Card; public BattleChainBadge Badge; }
        [SerializeField] BattleChainBadge m_prefab;
        [SerializeField] Camera m_camera;
        readonly List<Entry> m_entries = new List<Entry>();
        public void Add(DuelViewChange change)
        {
            var badge = Instantiate(m_prefab, transform); badge.Bind(change.LinkNumber);
            m_entries.Add(new Entry { Chain = change.ChainId, Number = change.LinkNumber, Card = change.InstanceId, Badge = badge });
        }
        // 重新连接时服务器只给当前场面，只有本地播过发动的链节才有标记。
        public bool Emphasize(DuelViewChange change)
        {
            foreach (var entry in m_entries)
            {
                if (entry.Chain != change.ChainId || entry.Number != change.LinkNumber) continue;
                entry.Badge.Emphasize(change.IsNegated);
                return true;
            }
            return false;
        }
        public void Remove(DuelViewChange change)
        {
            int index = m_entries.FindIndex(x => x.Chain == change.ChainId && x.Number == change.LinkNumber);
            Destroy(m_entries[index].Badge.gameObject);
            m_entries.RemoveAt(index);
        }
        readonly Dictionary<(int Card, ZoneRef Zone), int> m_offsets = new();
        public void Refresh(BattleSceneController scene, DuelView view)
        {
            if (m_entries.Count == 0) return;
            m_offsets.Clear();
            foreach (var entry in m_entries)
            {
                bool visible = view.TryCard(entry.Card, out var card);
                if (entry.Badge.gameObject.activeSelf != visible) entry.Badge.gameObject.SetActive(visible);
                if (!visible) continue;
                bool onField = card.Zone.IsSlot;
                var key = (onField ? entry.Card : 0, card.Zone);
                m_offsets.TryGetValue(key, out int offset); m_offsets[key] = offset + 1;
                Vector3 anchor = onField ? scene.CardObject(entry.Card).ActionWorldAnchor : scene.RegionAnchor(card.Zone);
                entry.Badge.transform.SetPositionAndRotation(anchor + Vector3.up * 3 + Vector3.right * offset * 5, m_camera.transform.rotation);
            }
        }
        public void Clear()
        { foreach (var entry in m_entries) Destroy(entry.Badge.gameObject); m_entries.Clear(); }
    }
}
