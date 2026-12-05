using System;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace WarmupBotsTweaks
{
    /// <summary>
    /// 服务端模组入口（无 Harmony）：每张地图挂一个 WarmupBotsBehavior，
    /// 只读写公开字段/公开 API，不替换 GameModel、不 patch 游戏方法。
    /// </summary>
    public class WarmupBotsSubModule : MBSubModuleBase
    {
        public const string Version = "v1.0.0";

        private static Mission _hookedMission;

        /// <summary>模块被加载时最早的一次回调（用于确认模组确实被服务端加载）。</summary>
        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();

            try
            {
                WarmupBotsConfig.EnsureLoaded();
                WarmupBotsConfig.Log("SubModule 已加载 v" + Version + "（无 Harmony）");
            }
            catch (Exception e)
            {
                WarmupBotsConfig.Log("OnSubModuleLoad 失败：" + e.Message);
            }
        }

        public override void OnMultiplayerGameStart(Game game, object initializerObject)
        {
            base.OnMultiplayerGameStart(game, initializerObject);

            try
            {
                WarmupBotsConfig.EnsureLoaded();
                WarmupBotsConfig.Log("多人游戏开始 | 启用=" + WarmupBotsConfig.Enabled
                    + " 仅领军模式=" + WarmupBotsConfig.OnlyCaptainMode);
            }
            catch (Exception e)
            {
                WarmupBotsConfig.Log("OnMultiplayerGameStart 失败：" + e.Message);
            }
        }

        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            base.OnMissionBehaviorInitialize(mission);

            if (!GameNetwork.IsServer || mission == null)
            {
                return;
            }

            try
            {
                WarmupBotsConfig.EnsureLoaded();

                if (ReferenceEquals(mission, _hookedMission))
                {
                    return;
                }

                _hookedMission = mission;

                if (mission.GetMissionBehavior<WarmupBotsBehavior>() != null)
                {
                    WarmupBotsConfig.Log("当前地图已存在 WarmupBotsBehavior，跳过重复挂载");
                    return;
                }

                mission.AddMissionBehavior(new WarmupBotsBehavior());
                WarmupBotsConfig.Log("已挂载 WarmupBotsBehavior（热身补兵）");
            }
            catch (Exception e)
            {
                WarmupBotsConfig.Log("OnMissionBehaviorInitialize 挂载失败：" + e);
            }
        }
    }
}
