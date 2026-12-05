using System;
using TaleWorlds.MountAndBlade;

namespace LifestealTweaks
{
    /// <summary>
    /// 判定层：谁算真人玩家、攻击者是不是坐骑、是否友伤/自伤。
    /// 口径宁严勿宽：只有真人攻击才回血，AI 永不回血，友伤默认不算。
    /// </summary>
    internal static class LifestealRules
    {
        /// <summary>是否真人玩家控制（不含坐骑、不含 AI）。</summary>
        public static bool IsHumanPlayer(Agent agent)
        {
            if (agent == null)
            {
                return false;
            }

            try
            {
                if (!agent.IsHuman)
                {
                    return false;
                }

                // 先排除 AI：服务端 bot 的 Controller 固定是 AI。
                if (agent.IsAIControlled)
                {
                    return false;
                }

                if (agent.MissionPeer != null)
                {
                    return true;
                }

                if (agent.IsPlayerControlled)
                {
                    return true;
                }

                // 服务端上拿不到 peer 的人形 agent 不当作真人，宁可少回血也不误判 bot。
                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 把造成伤害的 agent 解析回真人的骑手：攻击者是马就取骑手，骑手不是真人返回 null。
        /// </summary>
        public static Agent ResolveHealer(Agent affectorAgent, out bool viaMount)
        {
            viaMount = false;

            if (affectorAgent == null)
            {
                return null;
            }

            try
            {
                if (affectorAgent.IsMount)
                {
                    Agent rider = affectorAgent.RiderAgent;
                    if (rider != null && IsHumanPlayer(rider))
                    {
                        viaMount = true;
                        return rider;
                    }

                    // 无人骑乘的马、AI 骑手的马：不回血。
                    return null;
                }

                return IsHumanPlayer(affectorAgent) ? affectorAgent : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>两个 agent 是否同一队（任一方队伍取不到时返回 false）。</summary>
        public static bool IsSameTeam(Agent first, Agent second)
        {
            if (first == null || second == null)
            {
                return false;
            }

            try
            {
                Team firstTeam = first.Team;
                Team secondTeam = second.Team;
                return firstTeam != null && secondTeam != null && ReferenceEquals(firstTeam, secondTeam);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>是否“自己或自己的坐骑”：这类目标永远不回血，取不到信息时按 true 处理。</summary>
        public static bool IsOwnSelfOrMount(Agent healer, Agent victim)
        {
            if (healer == null || victim == null)
            {
                return true;
            }

            try
            {
                if (ReferenceEquals(healer, victim))
                {
                    return true;
                }

                if (ReferenceEquals(healer.MountAgent, victim))
                {
                    return true;
                }

                // 骑手与坐骑的相互引用（下马后 MountAgent 可能已清空，用 RiderAgent 兜底）。
                if (ReferenceEquals(victim.RiderAgent, healer))
                {
                    return true;
                }

                // 同一个玩家名下的 agent（玩家的马即使暂时无人骑，也属于该玩家）。
                MissionPeer healerPeer = healer.MissionPeer;
                MissionPeer victimOwner = victim.OwningAgentMissionPeer;
                if (healerPeer != null && ReferenceEquals(healerPeer, victimOwner))
                {
                    return true;
                }

                return false;
            }
            catch
            {
                return true;
            }
        }

        public static string Describe(Agent agent)
        {
            if (agent == null)
            {
                return "<null>";
            }

            try
            {
                return agent.Name ?? "<unnamed>";
            }
            catch
            {
                return "<agent>";
            }
        }
    }
}
