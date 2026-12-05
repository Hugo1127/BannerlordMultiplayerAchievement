using System;
using System.Reflection;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.ComponentInterfaces;

namespace ChargeTweaks
{
    /// <summary>
    /// 服务端模组入口：AddModel 注册 ChargeDamageModel（后加入的模型优先），
    /// 每张地图再用反射写私有后备字段兜底；setter 不可用，所以配置懒加载。
    /// </summary>
    public class ChargeTweaksSubModule : MBSubModuleBase
    {
        public const string Version = "v1.0.0";

        private static readonly FieldInfo DamageModelField =
            typeof(MissionGameModels).GetField("<AgentApplyDamageModel>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

        protected override void InitializeGameStarter(Game game, IGameStarter gameStarter)
        {
            base.InitializeGameStarter(game, gameStarter);

            ChargeConfig.EnsureLoaded();

            try
            {
                if (gameStarter == null)
                {
                    Console.WriteLine("[ChargeTweaks] InitializeGameStarter: gameStarter 为空，跳过注册");
                    return;
                }

                gameStarter.AddModel(new ChargeDamageModel());
                Console.WriteLine("[ChargeTweaks] 已注册 ChargeDamageModel | 玩家倍率=" + ChargeConfig.PlayerMultiplier + " AI倍率=" + ChargeConfig.BotMultiplier);
            }
            catch (Exception e)
            {
                Console.WriteLine("[ChargeTweaks] InitializeGameStarter 注册失败（将走运行时兜底）：" + e);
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

            ChargeConfig.EnsureLoaded();
            TryInstallFallback("OnMissionBehaviorInitialize");
        }

        /// <summary>兜底：直接把当前 MissionGameModels 的伤害模型替换掉。</summary>
        private static void TryInstallFallback(string source)
        {
            try
            {
                MissionGameModels models = MissionGameModels.Current;
                if (models == null)
                {
                    return;
                }

                if (models.AgentApplyDamageModel is ChargeDamageModel)
                {
                    return; // 通过 AddModel 注册的路径已生效
                }

                if (DamageModelField == null)
                {
                    Console.WriteLine("[ChargeTweaks] " + source + ": 找不到 AgentApplyDamageModel 后备字段，兜底失败");
                    return;
                }

                DamageModelField.SetValue(models, new ChargeDamageModel());
                Console.WriteLine("[ChargeTweaks] " + source + ": 已强制替换伤害模型 | 玩家倍率=" + ChargeConfig.PlayerMultiplier + " AI倍率=" + ChargeConfig.BotMultiplier);
            }
            catch (Exception e)
            {
                Console.WriteLine("[ChargeTweaks] " + source + ": 兜底替换失败：" + e);
            }
        }
    }
}
