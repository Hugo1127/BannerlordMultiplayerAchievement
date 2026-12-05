using System;
using System.Reflection;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace WarmupBotsTweaks
{
    /// <summary>
    /// 运行时状态与 API 自检：本模组靠把 public 字段 WarmupComponent 置空来放开热身门，
    /// 启动时反射校验字段名与可写性，校验失败只降级为“不生效”，绝不崩溃。
    /// </summary>
    public static class WarmupBotsRuntime
    {
        /// <summary>公开字段 WarmupComponent 是否可用。</summary>
        public static bool ApiValid { get; private set; } = true;

        private static bool _validated;

        public static void ValidateApi()
        {
            if (_validated)
            {
                return;
            }

            _validated = true;

            try
            {
                FieldInfo field = typeof(MissionMultiplayerGameModeBase).GetField(
                    "WarmupComponent",
                    BindingFlags.Public | BindingFlags.Instance);

                MethodInfo getMissionType = typeof(MissionMultiplayerGameModeBase).GetMethod(
                    "GetMissionType",
                    BindingFlags.Public | BindingFlags.Instance);

                ApiValid = field != null
                    && field.FieldType == typeof(MultiplayerWarmupComponent)
                    && !field.IsInitOnly
                    && !field.IsLiteral;

                if (ApiValid)
                {
                    WarmupBotsConfig.Log("API 校验通过: MissionMultiplayerGameModeBase.WarmupComponent 是 public 可写字段"
                        + "，GetMissionType=" + (getMissionType != null ? "可用" : "缺失(将回退到 MissionLobbyComponent)"));
                }
                else
                {
                    WarmupBotsConfig.Log("API 校验失败: 找不到可写的 WarmupComponent 字段，热身补兵不会生效（服务器继续正常运行）");
                }
            }
            catch (Exception e)
            {
                ApiValid = false;
                WarmupBotsConfig.Log("API 校验异常: " + e.Message + "，热身补兵不会生效");
            }
        }

        public static string PeerName(MissionPeer peer)
        {
            try
            {
                if (peer == null)
                {
                    return "<null>";
                }

                VirtualPlayer player = peer.Peer;
                if (player != null && !string.IsNullOrEmpty(player.UserName))
                {
                    return player.UserName;
                }
            }
            catch
            {
                // 忽略
            }

            return "<peer>";
        }
    }
}
