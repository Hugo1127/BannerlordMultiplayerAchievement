using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace MountedArcheryTweaks
{
    /// <summary>
    /// 判定层：谁、拿什么、什么状态下吃骑射加成（真人 + 骑马 + 弓/弩），异常一律返回 false。
    /// 注意导弹命中时 AttackerWeapon 是箭矢而不是弓，所以伤害钩子必须同时认「弓」和「箭」。
    /// </summary>
    internal static class MountedArcherRules
    {
        /// <summary>是否属于本模组认的“骑射武器”：弓，或（开关打开时）弩。</summary>
        public static bool IsBowLike(WeaponComponentData weapon)
        {
            if (weapon == null)
            {
                return false;
            }

            WeaponClass weaponClass = weapon.WeaponClass;
            if (weaponClass == WeaponClass.Bow)
            {
                return true;
            }

            return MountedArcheryConfig.AffectCrossbow && weaponClass == WeaponClass.Crossbow;
        }

        /// <summary>是否是「飞行中的弹药」：箭，或（开关打开时）弩矢。</summary>
        public static bool IsAmmoLike(WeaponComponentData weapon)
        {
            if (weapon == null)
            {
                return false;
            }

            WeaponClass weaponClass = weapon.WeaponClass;
            if (weaponClass == WeaponClass.Arrow)
            {
                return true;
            }

            return MountedArcheryConfig.AffectCrossbow && weaponClass == WeaponClass.Bolt;
        }

        /// <summary>命中结算时认可的攻击武器：弓本身或飞出去的箭（导弹命中拿到的是箭）。</summary>
        public static bool IsMountedArcheryHitWeapon(WeaponComponentData weapon)
        {
            return IsBowLike(weapon) || IsAmmoLike(weapon);
        }

        /// <summary>是否真人玩家控制（服务端上：有 MissionPeer / IsPlayerControlled / 非 AI）。</summary>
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

                if (agent.MissionPeer != null)
                {
                    return true;
                }

                if (agent.IsPlayerControlled)
                {
                    return true;
                }

                return !agent.IsAIControlled;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>是否“真人 + 当前正在骑马”。</summary>
        public static bool IsMountedPlayer(Agent agent)
        {
            if (agent == null)
            {
                return false;
            }

            try
            {
                if (!agent.IsActive() || !agent.HasMount)
                {
                    return false;
                }

                if (agent.MountAgent == null)
                {
                    return false;
                }

                return IsHumanPlayer(agent);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>属性重算/散布判定：手持的必须是弓（或开关允许的弩）。</summary>
        public static bool ShouldEmpower(Agent agent, WeaponComponentData weapon)
        {
            if (!MountedArcheryConfig.IsEnabled())
            {
                return false;
            }

            if (!IsBowLike(weapon))
            {
                return false;
            }

            return IsMountedPlayer(agent);
        }

        /// <summary>命中结算判定：弓或箭都算。</summary>
        public static bool ShouldEmpowerHit(Agent agent, WeaponComponentData weapon)
        {
            if (!MountedArcheryConfig.IsEnabled())
            {
                return false;
            }

            if (!IsMountedArcheryHitWeapon(weapon))
            {
                return false;
            }

            return IsMountedPlayer(agent);
        }
    }
}
