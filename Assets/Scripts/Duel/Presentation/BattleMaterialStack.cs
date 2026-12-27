using System.Collections.Generic;
using UnityEngine;

namespace AChen.Duel.Presentation
{
    /// <summary>按移入顺序保留叠放层级。席位快照中的卡片列表可能在每次结算后重新排序。</summary>
    internal sealed class BattleMaterialStack
    {
        readonly List<int> m_order = new();
        readonly Dictionary<int, CardView> m_materials = new();
        readonly Dictionary<int, CardView> m_hosts = new();

        public void Update(DuelView view, bool reset)
        {
            if (reset) m_order.Clear();
            m_materials.Clear();
            m_hosts.Clear();
            foreach (var card in view.Cards)
            {
                if (card.Zone.Kind == DuelZone.Material)
                {
                    m_materials.Add(card.InstanceId, card);
                    if (!m_order.Contains(card.InstanceId)) m_order.Add(card.InstanceId);
                }
                else if (card.Zone.IsSlot && card.MaterialCount > 0)
                    m_hosts.Add(card.InstanceId, card);
            }
            for (int i = m_order.Count - 1; i >= 0; --i)
                if (!m_materials.ContainsKey(m_order[i])) m_order.RemoveAt(i);
        }

        // 主卡还在额外卡组时，对手的席位只知道素材已移出，不能提前获知主卡身份。
        public bool WaitingForHost(int id) => m_materials.TryGetValue(id, out var card) && !m_hosts.ContainsKey(card.HostInstanceId);
        public int HostId(int id) => m_materials.TryGetValue(id, out var card) ? card.HostInstanceId : 0;
        public bool IsHost(int id) => m_hosts.ContainsKey(id);
        public CardView Host(CardView material) => m_hosts[material.HostInstanceId];
        public int Layer(CardView material)
        {
            int layer = 0;
            foreach (int id in m_order)
            {
                if (id == material.InstanceId) break;
                if (m_materials[id].HostInstanceId == material.HostInstanceId) layer++;
            }
            return layer;
        }

        public static float Height(int count) => Mathf.Min(count * .16f, 1.25f);

        public static BattleCardPose Under(BattleCardPose host, int index, int count)
        {
            float side = count == 1 ? -.78f : Mathf.Lerp(-.92f, .92f, (float)index / (count - 1));
            float depth = Height(count) * (count - index) / count;
            var position = host.Position + host.Rotation * new Vector3(side, -depth, .38f);
            return new BattleCardPose(position, host.Rotation, Quaternion.identity, Vector3.zero, Vector3.one,
                Vector3.zero, Quaternion.identity, Quaternion.identity, false);
        }

        static float Smooth(float start, float end, float t) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, t));

        public static BattleCardPose Gather(BattleCardPose from, BattleCardPose to, float order, float t)
        {
            float travel = Smooth(.13f * order, .44f + .13f * order, t);
            return BattleCardPose.Lerp(from, to, travel, 2.8f + 1.7f * order);
        }

        public static BattleCardPose Land(BattleCardPose from, BattleCardPose to, float t)
        {
            // 素材先合拢，主卡再从额外卡组翻至牌叠上方，最后垂直落下。
            var above = to.WithPosition(to.Position + Vector3.up * 5.2f);
            return t < .79f
                ? BattleCardPose.Lerp(from, above, Smooth(.38f, .79f, t), 3.4f)
                : BattleCardPose.Lerp(above, to, Smooth(.79f, 1f, t));
        }

        public static BattleCardPose Detach(BattleCardPose from, BattleCardPose to, float t)
        {
            var right = from.Rotation * Vector3.right;
            float direction = Mathf.Sign(Vector3.Dot(to.Position - from.Position, right));
            var drawn = from.WithPosition(from.Position + right * (direction * 5.4f));
            if (t < .34f) return BattleCardPose.Lerp(from, drawn, Smooth(0, .34f, t));
            return BattleCardPose.Lerp(drawn, to, Smooth(.34f, 1, t), 4.8f);
        }
    }
}
