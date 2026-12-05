# ChargeTweaks — 骑乘冲撞伤害倍率

服务端模组（v1.0.0）。只放大**真人玩家骑马撞人**的伤害，AI 骑兵保持原版，
并限制每秒放大次数，用来压低单位时间内的击杀/重生事件密度。

## 做法

替换服务端的 `AgentApplyDamageModel`（`MultiplayerAgentApplyDamageModel.ApplyGeneralDamageModifiers`），
只在 `IsAttackerAgentMount`（攻击者是马）时乘倍率，近战/远程/持械挥砍不受影响。

- 注册：`InitializeGameStarter` 里 `gameStarter.AddModel(...)`；每张地图初始化时再做一次反射兜底。
- 不替换 `AgentStatCalculateModel`，因此可以和 `LifestealTweaks`、`MountedArcheryTweaks` 同时启用。

## 配置：`charge_config.xml`

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `PlayerMultiplier` | 20.0 | 真人骑手冲撞倍率，1.0 = 原版，范围 (0, 1000] |
| `BotMultiplier` | 1.0 | AI 骑手冲撞倍率，1.0 = 原版 |
| `AffectFriendlyFire` | false | 友军被撞时是否也放大 |
| `MaxEmpoweredHitsPerSecond` | 8 | 每秒最多放大次数，0 = 不限制 |
| `MaxDamage` | 0 | 放大后单次伤害上限，0 = 不限制 |
| `LogDamage` | false | 每次放大在服务器控制台打一行日志 |

改完配置重启服务器（或换图）生效，不需要重新编译。

## 构建与部署

```powershell
.\src\ChargeTweaks\build.ps1 -SyncLib
```

环境要求与全部参数（`-ServerBin` / `-DotnetRoot` / `-DotnetRuntimeVersion`）见根目录 [README.md](../../README.md#编译)。

产物在 `bin\ChargeTweaks\`，复制到服务端 `Modules\ChargeTweaks\`，
再把 `ChargeTweaks` 加进 `_MODULES_` 列表（放在 `Multiplayer` 之后）。

## 注意

- 只装服务端；客户端不需要、也不应该装。
