using System;
using System.Collections.Generic;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace WarmupBotsTweaks
{
    /// <summary>
    /// 刷兵落点分散的公共实现：把同一 tick 的多个落点沿同心环铺开，避免 Agent 叠在一个坐标上。
    /// 原版热身期用 FFASpawnFrameBehavior、正式回合用 FlagDominationSpawnFrameBehavior，
    /// 两个都不是 sealed 且 GetSpawnFrame 是 virtual，所以各做一个子类共用一个布局计算。
    /// </summary>
    public sealed class SpawnSpreadLayout
    {
        // 金色角（≈137.5°），用于让相邻环的起点错开。
        private const double GoldenAngle = 2.399963229728653;

        private float _radius = 6f;
        private float _spacing = 1.1f;

        /// <summary>预计算好的落点（相对刷兵点，X = 侧向, Y = 前向），第一项是圆心。</summary>
        private Vec2[] _offsets = new Vec2[] { new Vec2(0f, 0f) };

        /// <summary>每个 BattleSide 各自的计数器（side 值：Defender=0 / Attacker=1）。</summary>
        private readonly Dictionary<int, int> _counters = new Dictionary<int, int>();

        private string _baseErrorLoggedFor;

        public void Configure(float radius, float spacing)
        {
            _radius = radius < 1f ? 1f : radius;
            if (_radius > 30f)
            {
                _radius = 30f;
            }

            _spacing = spacing < 0.6f ? 0.6f : spacing;
            if (_spacing > 6f)
            {
                _spacing = 6f;
            }

            var points = new List<Vec2>(160);
            points.Add(new Vec2(0f, 0f));

            int rings = (int)(_radius / _spacing);
            if (rings < 1)
            {
                rings = 1;
            }

            for (int ring = 1; ring <= rings; ring++)
            {
                float ringRadius = ring * _spacing;

                // 圆周长 / 间距 ≈ 该环能放的格点数（至少 6 个，避免内环太稀）。
                int count = (int)Math.Round(2.0 * Math.PI * ringRadius / _spacing);
                if (count < 6)
                {
                    count = 6;
                }

                double phase = ring * GoldenAngle;

                for (int i = 0; i < count; i++)
                {
                    double angle = phase + 2.0 * Math.PI * i / count;
                    points.Add(new Vec2(
                        (float)(Math.Cos(angle) * ringRadius),
                        (float)(Math.Sin(angle) * ringRadius)));
                }
            }

            _offsets = points.ToArray();
            _counters.Clear();
        }

        /// <summary>当前配置下的格点总数（调试日志用）。</summary>
        public int SlotCount
        {
            get { return _offsets.Length; }
        }

        public void LogBaseError(string kind, Exception e)
        {
            if (string.Equals(_baseErrorLoggedFor, kind, StringComparison.Ordinal))
            {
                return;
            }

            _baseErrorLoggedFor = kind;
            WarmupBotsConfig.Log("刷兵点分散: 原版 " + kind + ".GetSpawnFrame 抛异常(" + e.Message
                + ")，本次返回 Identity，后续继续重试");
        }

        /// <summary>把原版刷兵点平移到螺旋格点上；任何异常都退回原帧。</summary>
        public MatrixFrame Apply(MatrixFrame frame, Team team)
        {
            if (frame.IsIdentity)
            {
                return frame;
            }

            try
            {
                Vec2[] offsets = _offsets;
                if (offsets == null || offsets.Length == 0)
                {
                    return frame;
                }

                int side = team == null ? -1 : (int)team.Side;

                int index;
                _counters.TryGetValue(side, out index);
                _counters[side] = index + 1;

                int slot = index % offsets.Length;
                int pass = index / offsets.Length;

                Vec2 offset = offsets[slot];

                // 同一个格点被第二轮、第三轮复用时，旋转一点并稍微外扩，避免和上一批完全重合。
                if (pass > 0)
                {
                    int cappedPass = pass > 6 ? 6 : pass;
                    double angle = cappedPass * 0.6458; // ≈37°/轮
                    float cs = (float)Math.Cos(angle);
                    float sn = (float)Math.Sin(angle);
                    float x = offset.X * cs - offset.Y * sn;
                    float y = offset.X * sn + offset.Y * cs;
                    float scale = 1f + 0.06f * cappedPass;
                    offset = new Vec2(x * scale, y * scale);
                }

                Vec3 sideAxis = frame.rotation.s;
                Vec3 forwardAxis = frame.rotation.f;

                MatrixFrame spread = frame;
                spread.origin = frame.origin + sideAxis * offset.X + forwardAxis * offset.Y;
                return spread;
            }
            catch
            {
                // 分散失败就退回原版刷兵点，宁可堆一点也不能不刷。
                return frame;
            }
        }
    }

    /// <summary>正式回合阶段的原版刷兵点行为（FlagDomination）+ 落点分散。</summary>
    public sealed class SpreadSpawnFrameBehavior : FlagDominationSpawnFrameBehavior
    {
        private readonly SpawnSpreadLayout _layout = new SpawnSpreadLayout();

        public void Configure(float radius, float spacing)
        {
            _layout.Configure(radius, spacing);
        }

        public int SlotCount
        {
            get { return _layout.SlotCount; }
        }

        public override MatrixFrame GetSpawnFrame(Team team, bool hasMount, bool isReinforcement)
        {
            MatrixFrame frame;

            try
            {
                frame = base.GetSpawnFrame(team, hasMount, isReinforcement);
            }
            catch (Exception e)
            {
                _layout.LogBaseError("FlagDominationSpawnFrameBehavior", e);
                return MatrixFrame.Identity;
            }

            return _layout.Apply(frame, team);
        }
    }

    /// <summary>热身阶段的原版刷兵点行为（FFA）+ 落点分散；领军服热身期用的就是 FFA。</summary>
    public sealed class SpreadFfaSpawnFrameBehavior : FFASpawnFrameBehavior
    {
        private readonly SpawnSpreadLayout _layout = new SpawnSpreadLayout();

        public void Configure(float radius, float spacing)
        {
            _layout.Configure(radius, spacing);
        }

        public int SlotCount
        {
            get { return _layout.SlotCount; }
        }

        public override MatrixFrame GetSpawnFrame(Team team, bool hasMount, bool isReinforcement)
        {
            MatrixFrame frame;

            try
            {
                frame = base.GetSpawnFrame(team, hasMount, isReinforcement);
            }
            catch (Exception e)
            {
                _layout.LogBaseError("FFASpawnFrameBehavior", e);
                return MatrixFrame.Identity;
            }

            return _layout.Apply(frame, team);
        }
    }
}
