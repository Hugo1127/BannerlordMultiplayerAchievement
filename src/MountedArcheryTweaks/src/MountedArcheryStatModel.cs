using System;
using System.Globalization;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace MountedArcheryTweaks
{
    /// <summary>
    /// 服务端属性模型替换，只对真人玩家骑射生效：基础散布、远程伤害倍率、属性后处理
    /// （把原版骑乘瞄准惩罚按比例除回，缩放散布惩罚与拉弓/装填速度）。
    /// 原版惩罚公式：p = 0.3 - 骑术*0.003，f = 15 - 骑术*0.15。
    /// </summary>
    public sealed class MountedArcheryStatModel : MultiplayerAgentStatCalculateModel
    {
        private const float LogIntervalSeconds = 1f;

        private Mission _logMission;
        private float _nextStatsLogTime;
        private float _nextDamageLogTime;

        // ───────────────────────── ① 基础散布 ─────────────────────────

        public override float GetWeaponInaccuracy(Agent agent, WeaponComponentData weapon, int weaponSkill)
        {
            float value = base.GetWeaponInaccuracy(agent, weapon, weaponSkill);

            try
            {
                if (!MountedArcherRules.ShouldEmpower(agent, weapon))
                {
                    return value;
                }

                float scaled = value * MountedArcheryConfig.PlayerAccuracyMultiplier;
                if (float.IsNaN(scaled) || float.IsInfinity(scaled) || scaled < 0f)
                {
                    return value;
                }

                if (MountedArcheryConfig.LogStats && ShouldLog(ref _nextStatsLogTime))
                {
                    Log(string.Format(
                        CultureInfo.InvariantCulture,
                        "基础散布 {0:F4} -> {1:F4} (x{2}) | 玩家={3}",
                        value,
                        scaled,
                        MountedArcheryConfig.PlayerAccuracyMultiplier,
                        DescribeAgent(agent)));
                }

                return scaled;
            }
            catch (Exception e)
            {
                MountedArcheryConfig.ReportError("GetWeaponInaccuracy", e);
                return value;
            }
        }

        // ───────────────────────── ② 远程伤害倍率 ─────────────────────────

        public override float GetWeaponDamageMultiplier(Agent agent, WeaponComponentData weapon)
        {
            float value = base.GetWeaponDamageMultiplier(agent, weapon);

            try
            {
                if (weapon == null)
                {
                    return value;
                }

                // 导弹命中时 weapon 是“箭/弩矢”；弓本身也会走到这里（少数路径）
                if (!MountedArcherRules.ShouldEmpowerHit(agent, weapon))
                {
                    return value;
                }

                float scaled = value * MountedArcheryConfig.PlayerDamageMultiplier;
                if (float.IsNaN(scaled) || float.IsInfinity(scaled) || scaled < 0f)
                {
                    return value;
                }

                if (MountedArcheryConfig.LogDamage && ShouldLog(ref _nextDamageLogTime))
                {
                    Log(string.Format(
                        CultureInfo.InvariantCulture,
                        "骑射伤害倍率 {0:F2} -> {1:F2} (x{2}) 武器={3} | 玩家={4}",
                        value,
                        scaled,
                        MountedArcheryConfig.PlayerDamageMultiplier,
                        weapon.WeaponClass,
                        DescribeAgent(agent)));
                }

                return scaled;
            }
            catch (Exception e)
            {
                MountedArcheryConfig.ReportError("GetWeaponDamageMultiplier", e);
                return value;
            }
        }

        // ───────────────────────── ③ 属性后处理 ─────────────────────────

        public override void UpdateAgentStats(Agent agent, AgentDrivenProperties agentDrivenProperties)
        {
            base.UpdateAgentStats(agent, agentDrivenProperties);

            try
            {
                if (!MountedArcheryConfig.IsEnabled())
                {
                    return;
                }

                if (agent == null || agentDrivenProperties == null)
                {
                    return;
                }

                // 只有「手持弓/弩」时才改，避免影响骑马持剑的挥砍/突刺速度
                if (!TryGetWieldedBow(agent, out WeaponComponentData weapon))
                {
                    return;
                }

                if (!MountedArcherRules.ShouldEmpower(agent, weapon))
                {
                    return;
                }

                ApplyMountedTweaks(agent, agentDrivenProperties);
            }
            catch (Exception e)
            {
                MountedArcheryConfig.ReportError("UpdateAgentStats", e);
            }
        }

        private void ApplyMountedTweaks(Agent agent, AgentDrivenProperties adp)
        {
            float inaccuracyBefore = adp.WeaponInaccuracy;
            float movementBefore = adp.WeaponMaxMovementAccuracyPenalty;
            float readySpeedBefore = adp.ThrustOrRangedReadySpeedMultiplier;
            float reloadBefore = adp.ReloadSpeed;

            float keep = MountedArcheryConfig.PlayerMountedPenaltyFactor;
            int riding = GetEffectiveSkill(agent, DefaultSkills.Riding);

            // ── ③-1 把原版乘性骑射惩罚按 keep 比例除回 ──
            float p = 0.3f - riding * 0.003f;
            if (p > 0f)
            {
                adp.ThrustOrRangedReadySpeedMultiplier = ReapplyPenalty(adp.ThrustOrRangedReadySpeedMultiplier, 1f - p, keep);
                adp.ReloadSpeed = ReapplyPenalty(adp.ReloadSpeed, 1f - p, keep);
                adp.WeaponBestAccuracyWaitTime = ReapplyPenalty(adp.WeaponBestAccuracyWaitTime, 1f + p, keep);
            }

            float f = 15f - riding * 0.15f;
            if (f > 0f)
            {
                adp.WeaponInaccuracy = ReapplyPenalty(adp.WeaponInaccuracy, 1f + f, keep);
            }

            // ── ③-2 四类“绝对赋值”的散布惩罚 × 精度倍率 ──
            float accuracy = MountedArcheryConfig.PlayerAccuracyMultiplier;
            adp.WeaponMaxMovementAccuracyPenalty = SafeMul(adp.WeaponMaxMovementAccuracyPenalty, accuracy);
            adp.WeaponMaxUnsteadyAccuracyPenalty = SafeMul(adp.WeaponMaxUnsteadyAccuracyPenalty, accuracy);
            adp.WeaponRotationalAccuracyPenaltyInRadians = SafeMul(adp.WeaponRotationalAccuracyPenaltyInRadians, accuracy);
            adp.WeaponExternalAccelerationAccuracyPenalty = SafeMul(adp.WeaponExternalAccelerationAccuracyPenalty, accuracy);

            // ── ③-3 拉弓 / 装填（不碰箭速）──
            float drawSpeed = MountedArcheryConfig.PlayerDrawSpeedMultiplier;
            adp.ThrustOrRangedReadySpeedMultiplier = SafeMul(adp.ThrustOrRangedReadySpeedMultiplier, drawSpeed);
            adp.ReloadSpeed = SafeMul(adp.ReloadSpeed, drawSpeed);

            if (MountedArcheryConfig.LogStats && ShouldLog(ref _nextStatsLogTime))
            {
                Log(string.Format(
                    CultureInfo.InvariantCulture,
                    "骑射属性 | 玩家={0} 骑术={1} 散布={2:F4}->{3:F4} 移动惩罚={4:F4}->{5:F4} 拉弓={6:F2}->{7:F2} 装填={8:F2}->{9:F2} 惩罚保留={10}",
                    DescribeAgent(agent),
                    riding,
                    inaccuracyBefore,
                    adp.WeaponInaccuracy,
                    movementBefore,
                    adp.WeaponMaxMovementAccuracyPenalty,
                    readySpeedBefore,
                    adp.ThrustOrRangedReadySpeedMultiplier,
                    reloadBefore,
                    adp.ReloadSpeed,
                    keep));
            }
        }

        /// <summary>
        /// base 已把绝对值 v0 乘上 appliedFactor；这里还原成 v0 × (1 + (appliedFactor-1) × keep)。
        /// keep=1 保持原版，keep=0 完全取消惩罚。
        /// </summary>
        private static float ReapplyPenalty(float value, float appliedFactor, float keep)
        {
            if (!(value > 0f) || float.IsInfinity(value) || appliedFactor <= 0f)
            {
                return value;
            }

            float restored = value / appliedFactor;
            float result = restored * (1f + (appliedFactor - 1f) * keep);
            return Sanitize(result, value);
        }

        private static float SafeMul(float value, float multiplier)
        {
            if (multiplier == 1f)
            {
                return value;
            }

            float result = value * multiplier;
            return Sanitize(result, value);
        }

        private static float Sanitize(float candidate, float fallback)
        {
            if (float.IsNaN(candidate) || float.IsInfinity(candidate) || candidate < 0f)
            {
                return fallback;
            }

            return candidate;
        }

        private static bool TryGetWieldedBow(Agent agent, out WeaponComponentData weapon)
        {
            weapon = null;

            try
            {
                MissionWeapon wielded = agent.WieldedWeapon;
                if (wielded.IsEmpty)
                {
                    return false;
                }

                weapon = wielded.CurrentUsageItem;
                return MountedArcherRules.IsBowLike(weapon);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>同一秒内只允许一条同类日志，避免控制台刷屏拖慢 tick。</summary>
        private bool ShouldLog(ref float nextTime)
        {
            Mission mission = Mission.Current;
            float now = mission != null ? mission.CurrentTime : 0f;

            if (!ReferenceEquals(mission, _logMission))
            {
                _logMission = mission;
                _nextStatsLogTime = 0f;
                _nextDamageLogTime = 0f;
            }

            if (now < nextTime)
            {
                return false;
            }

            nextTime = now + LogIntervalSeconds;
            return true;
        }

        private static string DescribeAgent(Agent agent)
        {
            if (agent == null)
            {
                return "<null>";
            }

            try
            {
                return string.IsNullOrEmpty(agent.Name) ? ("#" + agent.Index) : agent.Name;
            }
            catch
            {
                return "<agent>";
            }
        }

        private static void Log(string message)
        {
            MountedArcheryConfig.Log(message);
        }
    }
}
