using System;

namespace LifestealTweaks
{
    /// <summary>
    /// 纯计算层：把实际伤害换算成回血量，不接触游戏对象，方便单独自检。
    /// 最多回满；单次上限仅在 MaxHealPerHit &gt; 0 时生效。
    /// </summary>
    internal static class LifestealHealMath
    {
        public static float ClampHeal(float damage, float multiplier, float maxPerHit, float missingHealth)
        {
            if (!(damage > 0f) || !(multiplier > 0f) || !(missingHealth > 0f))
            {
                return 0f;
            }

            float heal = damage * multiplier;
            if (!(heal > 0f) || float.IsNaN(heal) || float.IsInfinity(heal))
            {
                return 0f;
            }

            if (maxPerHit > 0f && heal > maxPerHit)
            {
                heal = maxPerHit;
            }

            if (heal > missingHealth)
            {
                heal = missingHealth;
            }

            return heal;
        }

        /// <summary>把小数血量累积成整点：返回本次可加的整点，余数写回 carry。</summary>
        public static int TakeWholePoints(float heal, ref float carry)
        {
            if (!(heal > 0f))
            {
                return 0;
            }

            float pending = heal + carry;
            if (float.IsNaN(pending) || float.IsInfinity(pending))
            {
                carry = 0f;
                return 0;
            }

            float whole = MathF.Floor(pending);
            carry = pending - whole;

            if (whole < 1f)
            {
                return 0;
            }

            if (whole > int.MaxValue)
            {
                carry = 0f;
                return int.MaxValue;
            }

            return (int)whole;
        }
    }
}
