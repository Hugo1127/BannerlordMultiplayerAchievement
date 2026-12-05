# MountedArcheryTweaks — 骑射加强

服务端模组（v1.0.0）。只加强**真人玩家骑马射箭**：伤害、散布、骑乘瞄准惩罚、拉弓/装填速度。
AI 弓骑兵、步射都不受影响。

## 做法

替换服务端的 `AgentStatCalculateModel`（`MultiplayerAgentStatCalculateModel`），三个钩子：

| 钩子 | 作用 |
| --- | --- |
| `GetWeaponInaccuracy` | 逐次瞄准/射击的基础散布 × 精度倍率 |
| `GetWeaponDamageMultiplier` | 远程命中 magnitude × 伤害倍率（护甲减伤之前） |
| `UpdateAgentStats` | 上马/换武器后重算属性：按比例撤掉原版骑乘瞄准惩罚，缩放四类散布惩罚、拉弓与装填速度 |

注册方式与 `ChargeTweaks` 相同：`AddModel` 注册 + 每张地图反射兜底；只动属性模型，
不碰 `AgentApplyDamageModel`，所以能和 `ChargeTweaks` 同时启用。

## 配置：`mounted_archery_config.xml`

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `Enabled` | true | 总开关 |
| `PlayerDamageMultiplier` | 1.5 | 骑射伤害倍率，安全区间 0~20 |
| `PlayerAccuracyMultiplier` | 0.6 | 散布倍率，<1 更准，安全区间 0.02~5 |
| `PlayerMountedPenaltyFactor` | 0.2 | 原版骑乘瞄准惩罚保留比例，0=取消、1=原版 |
| `PlayerDrawSpeedMultiplier` | 1.2 | 拉弓/装填速度倍率，安全区间 0.2~3 |
| `AffectCrossbow` | false | 是否把弩/弩矢也算进来 |
| `LogStats` / `LogDamage` | false | 排障日志，同一秒只打一条 |

超出安全区间的值会被夹回并告警；改完配置重启服务器（或换图）生效，不需要重新编译。

## 注意

导弹命中时传进伤害钩子的武器是**飞行中的箭/弩矢**，不是弓——代码里按“弓或箭”一起认。

## 构建与部署

```powershell
.\src\MountedArcheryTweaks\build.ps1 -SyncLib
```

环境要求与全部参数（`-ServerBin` / `-DotnetRoot` / `-DotnetRuntimeVersion`）见根目录 [README.md](../../README.md#编译)。

产物在 `bin\MountedArcheryTweaks\`，复制到服务端 `Modules\MountedArcheryTweaks\`，
再把 `MountedArcheryTweaks` 加进 `_MODULES_` 列表（放在 `Multiplayer` 之后）。
