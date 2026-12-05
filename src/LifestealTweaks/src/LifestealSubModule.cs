using System;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace LifestealTweaks
{
    /// <summary>
    /// 服务端模组入口：每张地图挂一个 LifestealMissionBehavior，监听 OnScoreHit。
    /// 不替换任何 GameModel，可与 ChargeTweaks / MountedArcheryTweaks 同时启用。
    /// </summary>
    public class LifestealSubModule : MBSubModuleBase
    {
        public const string Version = "v1.0.0";

        private static Mission _hookedMission;

        /// <summary>模块被加载时最早的一次回调（用于确认模组确实被服务端加载）。</summary>
        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();

            try
            {
                LifestealConfig.EnsureLoaded();
                LifestealConfig.Log("SubModule 已加载 v" + Version);
            }
            catch (Exception e)
            {
                LifestealConfig.Log("OnSubModuleLoad 失败：" + e.Message);
            }
        }

        public override void OnMultiplayerGameStart(Game game, object initializerObject)
        {
            base.OnMultiplayerGameStart(game, initializerObject);

            try
            {
                LifestealConfig.EnsureLoaded();
                LifestealConfig.Log("多人游戏开始 | 倍率=" + LifestealConfig.HealMultiplier
                    + " 友伤=" + LifestealConfig.CountFriendlyFire);
            }
            catch (Exception e)
            {
                LifestealConfig.Log("OnMultiplayerGameStart 失败：" + e.Message);
            }
        }

        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            base.OnMissionBehaviorInitialize(mission);

            if (!GameNetwork.IsServer)
            {
                return;
            }

            if (mission == null)
            {
                return;
            }

            try
            {
                LifestealConfig.EnsureLoaded();

                if (ReferenceEquals(mission, _hookedMission))
                {
                    return;
                }

                _hookedMission = mission;

                if (mission.GetMissionBehavior<LifestealMissionBehavior>() != null)
                {
                    LifestealConfig.Log("当前地图已存在吸血行为，跳过重复挂载");
                    return;
                }

                mission.AddMissionBehavior(new LifestealMissionBehavior());
                LifestealConfig.Log("已挂载 LifestealMissionBehavior（吸血行为）| 倍率="
                    + LifestealConfig.HealMultiplier
                    + " 友伤=" + LifestealConfig.CountFriendlyFire);
            }
            catch (Exception e)
            {
                LifestealConfig.Log("OnMissionBehaviorInitialize 挂载失败：" + e);
            }
        }
    }
}
