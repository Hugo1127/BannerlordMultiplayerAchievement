# LifestealTweaks — 吸血mod

服务端模组（v1.0.0）。真人玩家造成伤害时，按「伤害 × 回复倍率」给自己回血，
回血量不超过血量上限，也不会因为溢出伤害（打尸体/残血目标）而多回。

## 做法

不替换任何 GameModel，只在每张地图挂一个 `MissionBehavior` 监听 `OnScoreHit`：

- 拿到的 `damagedHp` 是真正扣掉的血量，等于原版结算结果，天然避免溢出多回；
- 骑马撞人/踩踏的伤害归给骑手；AI 造成的伤害不回血；
- 因为不替换 `AgentApplyDamageModel` / `AgentStatCalculateModel`，
  可以和 `ChargeTweaks`、`MountedArcheryTweaks` 同时启用。

## 配置：`lifesteal_config.xml`

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `Enabled` | true | 总开关，false 时完全按原版 |
| `HealMultiplier` | 0.5 | 回复倍率，1.0 = 回复等量血量，范围 0~100 |
| `MaxHealPerHit` | 0 | 单次回血上限，0 = 不限制 |
| `CountFriendlyFire` | false | 是否把友军伤害也算作吸血来源 |
| `LogHeal` | false | 每次回血打一行日志 |

低倍率产生的零碎血量按整数点累积，攒够 1 点才加，避免每一下都因向上取整多回。
改完配置重启服务器（或换图）生效，不需要重新编译。

## 日志

控制台 + 模块目录下 `lifesteal.log`（超过 2MB 自动清空重写）。
钩子内连续异常达到 10 次会自动停用吸血，服务器继续正常运行。

## 构建与部署

```powershell
.\src\LifestealTweaks\build.ps1 -SyncLib
```

环境要求与全部参数（`-ServerBin` / `-DotnetRoot` / `-DotnetRuntimeVersion`）见根目录 [README.md](../../README.md#编译)。

产物在 `bin\LifestealTweaks\`，复制到服务端 `Modules\LifestealTweaks\`，
再把 `LifestealTweaks` 加进 `_MODULES_` 列表（放在 `Multiplayer` 之后）。
