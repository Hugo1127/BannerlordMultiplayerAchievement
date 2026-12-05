using System;
using System.Reflection;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace MountedArcheryTweaks
{
    /// <summary>
    /// 服务端模组入口：AddModel 注册 MountedArcheryStatModel，每张地图反射写
    /// AgentStatCalculateModel 后备字段兜底；只替换属性模型，与 ChargeTweaks 不冲突。
    /// </summary>
    public class MountedArcherySubModule : MBSubModuleBase
    {
        public const string Version = "v1.0.0";

        private static readonly FieldInfo StatModelField =
            typeof(MissionGameModels).GetField("<AgentStatCalculateModel>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

        private static Mission _hookedMission;

        /// <summary>模块被加载时最早的一次回调（用于确认模组确实被服务端加载）。</summary>
        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();

            try
            {
                MountedArcheryConfig.EnsureLoaded();
                MountedArcheryConfig.Log("SubModule 已加载 v" + Version);
            }
            catch (Exception e)
            {
                MountedArcheryConfig.Log("OnSubModuleLoad 失败：" + e.Message);
            }
        }

        protected override void InitializeGameStarter(Game game, IGameStarter gameStarter)
        {
            base.InitializeGameStarter(game, gameStarter);

            try
            {
                MountedArcheryConfig.EnsureLoaded();

                if (gameStarter == null)
                {
                    MountedArcheryConfig.Log("InitializeGameStarter: gameStarter 为空，跳过注册（将走运行时兜底）");
                    return;
                }

                gameStarter.AddModel(new MountedArcheryStatModel());
                MountedArcheryConfig.Log("已注册 MountedArcheryStatModel（骑射属性模型）");
            }
            catch (Exception e)
            {
                MountedArcheryConfig.Log("InitializeGameStarter 注册失败（将走运行时兜底）：" + e);
            }
        }

        public override void OnMultiplayerGameStart(Game game, object initializerObject)
        {
            base.OnMultiplayerGameStart(game, initializerObject);
            TryInstallFallback("OnMultiplayerGameStart");
        }

        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            base.OnMissionBehaviorInitialize(mission);

            if (!GameNetwork.IsServer)
            {
                return;
            }

            MountedArcheryConfig.EnsureLoaded();

            if (mission == null || ReferenceEquals(mission, _hookedMission))
            {
                return;
            }

            _hookedMission = mission;
            TryInstallFallback("OnMissionBehaviorInitialize");
        }

        /// <summary>兜底：直接把当前 MissionGameModels 的属性模型替换掉。</summary>
        private static void TryInstallFallback(string source)
        {
            try
            {
                MissionGameModels models = MissionGameModels.Current;
                if (models == null)
                {
                    return;
                }

                if (models.AgentStatCalculateModel is MountedArcheryStatModel)
                {
                    return; // AddModel 注册路径已生效
                }

                if (StatModelField == null)
                {
                    MountedArcheryConfig.Log(source + ": 找不到 AgentStatCalculateModel 后备字段，兜底失败");
                    return;
                }

                StatModelField.SetValue(models, new MountedArcheryStatModel());
                MountedArcheryConfig.Log(source + ": 已强制替换属性模型");
            }
            catch (Exception e)
            {
                MountedArcheryConfig.Log(source + ": 兜底替换失败：" + e);
            }
        }
    }
}
