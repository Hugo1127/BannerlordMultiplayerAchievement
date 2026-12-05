using System;
using System.Collections.Generic;
using System.Globalization;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace LifestealTweaks
{
    /// <summary>
    /// 吸血行为：每张地图挂一个，用 OnScoreHit 拿到真正扣掉的血量（damagedHp）来算吸血，
    /// 不替换 AgentApplyDamageModel，因此能和冲撞/骑射倍率同时生效；
    /// 服务端改 Agent.Health 会自动同步给客户端，无需自己发网络消息。
    /// </summary>
    public sealed class LifestealMissionBehavior : MissionBehavior
    {
        private readonly Dictionary<int, float> _carryByAgent = new Dictionary<int, float>();
        private readonly object _sync = new object();

        public override MissionBehaviorType BehaviorType
        {
            get { return MissionBehaviorType.Other; }
        }

        public override void OnScoreHit(
            Agent affectedAgent,
            Agent affectorAgent,
            WeaponComponentData attackerWeapon,
            bool isBlocked,
            bool isSiegeEngineHit,
            in Blow blow,
            in AttackCollisionData collisionData,
            float damagedHp,
            float hitDistance,
            float shotDifficulty)
        {
            if (!LifestealConfig.IsEnabled())
            {
                return;
            }

            try
            {
                HandleHit(affectedAgent, affectorAgent, isSiegeEngineHit, in blow, damagedHp);
            }
            catch (Exception e)
            {
                // 这个钩子每次命中都会进；异常绝不能往上抛进原生伤害流程。
                LifestealConfig.ReportError("OnScoreHit", e);
            }
        }

        private void HandleHit(Agent affectedAgent, Agent affectorAgent, bool isSiegeEngineHit, in Blow blow, float damagedHp)
        {
            if (affectedAgent == null || affectorAgent == null)
            {
                return;
            }

            if (!(damagedHp > 0f) || float.IsNaN(damagedHp) || float.IsInfinity(damagedHp))
            {
                return;
            }

            bool viaMount;
            Agent healer = LifestealRules.ResolveHealer(affectorAgent, out viaMount);
            if (healer == null || !healer.IsActive() || !(healer.Health > 0f))
            {
                return;
            }

            // 自己 / 自己的马：永远不回血（即使打开友伤）。
            if (LifestealRules.IsOwnSelfOrMount(healer, affectedAgent))
            {
                return;
            }

            // 友伤默认不算，避免两个队友互相砍刷血。
            if (!LifestealConfig.CountFriendlyFire && LifestealRules.IsSameTeam(healer, affectedAgent))
            {
                return;
            }

            float limit = healer.HealthLimit;
            if (!(limit > 0f))
            {
                return;
            }

            float current = healer.Health;
            if (!(current > 0f))
            {
                return;
            }

            float missing = limit - current;
            if (!(missing > 0f))
            {
                // 满血：清掉零碎累积，避免满血期间攒出一波爆发治疗。
                SetCarry(healer.Index, 0f);
                return;
            }

            float heal = LifestealHealMath.ClampHeal(
                damagedHp,
                LifestealConfig.HealMultiplier,
                LifestealConfig.MaxHealPerHit,
                missing);

            if (!(heal > 0f))
            {
                return;
            }

            // 只差不到 1 点：直接补满，避免“永远差 0.5 点”的观感问题。
            if (missing < 1f)
            {
                healer.Health = limit;
                SetCarry(healer.Index, 0f);
                LogHeal(healer, affectedAgent, viaMount, isSiegeEngineHit, damagedHp, limit - current, in blow);
                return;
            }

            int index = healer.Index;
            float carry = GetCarry(index);
            int points = LifestealHealMath.TakeWholePoints(heal, ref carry);
            if (points < 1)
            {
                SetCarry(index, carry);
                return;
            }

            float target = MathF.Min(limit, current + points);
            if (!(target > current))
            {
                SetCarry(index, carry);
                return;
            }

            healer.Health = target;

            if (target >= limit)
            {
                carry = 0f;
            }

            SetCarry(index, carry);
            LogHeal(healer, affectedAgent, viaMount, isSiegeEngineHit, damagedHp, target - current, in blow);
        }

        private float GetCarry(int agentIndex)
        {
            lock (_sync)
            {
                float carry;
                _carryByAgent.TryGetValue(agentIndex, out carry);
                return carry;
            }
        }

        private void SetCarry(int agentIndex, float carry)
        {
            lock (_sync)
            {
                if (carry > 0f)
                {
                    _carryByAgent[agentIndex] = carry;
                }
                else
                {
                    _carryByAgent.Remove(agentIndex);
                }
            }
        }

        private static void LogHeal(
            Agent healer,
            Agent victim,
            bool viaMount,
            bool isSiegeEngineHit,
            float damage,
            float healed,
            in Blow blow)
        {
            if (!LifestealConfig.LogHeal || !(healed > 0f))
            {
                return;
            }

            string source = viaMount ? "（坐骑）" : string.Empty;
            string siege = isSiegeEngineHit ? "（攻城器械）" : string.Empty;

            LifestealConfig.Log(string.Format(
                CultureInfo.InvariantCulture,
                "吸血 +{0:F1} (伤害 {1:F1} × {2}) 玩家={3}{4} 目标={5} 类型={6}{7}",
                healed,
                damage,
                LifestealConfig.HealMultiplier,
                LifestealRules.Describe(healer),
                source,
                LifestealRules.Describe(victim),
                blow.DamageType,
                siege));
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, blow);

            try
            {
                if (affectedAgent != null)
                {
                    SetCarry(affectedAgent.Index, 0f);
                }
            }
            catch
            {
                // 忽略
            }
        }

        protected override void OnEndMission()
        {
            base.OnEndMission();

            lock (_sync)
            {
                _carryByAgent.Clear();
            }
        }
    }
}
