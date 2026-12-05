# WarmupBotsTweaks — 领军模式热身补兵

服务端模组（v1.0.0）。让**领军（Captain）模式的热身阶段就有兵**，并避免一帧内刷出的兵
全部叠在同一个坐标（导致复活被挤住/卡墙/偶发崩溃）。

## 解决的问题

- `SpawningBehaviorBase.OnTick` 里有一道热身门，热身期直接跳过 `troopCount` 计算，所以场上只有玩家；
- 同一 tick 刷 N 个兵时，原版 `GetSpawnFrame` 每次都返回同一个刷兵点，N 个 `InitialPosition`
  完全重合。

## 做法（没有 Harmony，只用公开字段/公开 API）

1. 热身期把 `MissionMultiplayerGameModeBase.WarmupComponent` 这个 public 字段临时置空，
   让 `OnTick` 走 `== null` 分支，`troopCount` 照常按原版公式计算；
2. 给每个真人 peer 分配一个空阵型（复刻原版 `FlagDomination.SpawnAgents` 的判空规则），
   玩家出生后再调 `Team.AssignPlayerAsSergeantOfFormation` 补完整指派，阵型 UI 才正常；
3. 给「没有真人、且 `NumberOfBotsTeam1/2 > 0`」的阵营补一次阵型编队（AI 阵营补兵）；
4. 把 `SpawnComponent.SpawnFrameBehavior` 临时换成同心环分散版本（FFA / FlagDomination 各一个子类），
   正式回合开始自动还原。

本行为每帧最先 tick（`AddMissionBehavior` 追加到末尾 + `Mission.OnTick` 倒序遍历），
所以总是「先分配阵型/刷兵点，后由原版刷兵」。

## 配置：`warmup_bots_config.xml`

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `Enabled` | true | 总开关 |
| `OnlyCaptainMode` | true | 只在领军模式生效 |
| `LogSpawn` | false | 打分配阵型/指派队长/每 5 秒状态汇总的详细日志 |
| `GiveAiTeamsTroops` | true | 给纯 AI 阵营补一个编队 |
| `SpreadSpawnPositions` | true | 热身期分散刷兵落点（建议保持 true） |
| `SpawnSpreadRadius` | 6 | 分散半径（米），6~8 比较安全 |
| `SpawnSpreadSpacing` | 1.1 | 相邻落点间距（米），1.0~1.3 与阵型密度接近 |

## 启动自检

启动日志会预测客户端算出的 `MissionType`：只有服务器配置 `SingleSpawn=true` 且
`NumberOfBotsPerFormation>0` 时才是 Captain 模式，否则该模式下不会累加击杀成就。

## 构建与部署

```powershell
.\src\WarmupBotsTweaks\build.ps1 -SyncLib
```

环境要求与全部参数（`-ServerBin` / `-DotnetRoot` / `-DotnetRuntimeVersion`）见根目录 [README.md](../../README.md#编译)。

产物在 `bin\WarmupBotsTweaks\`，复制到服务端 `Modules\WarmupBotsTweaks\`，
再把 `WarmupBotsTweaks` 加进 `_MODULES_` 列表（放在 `Multiplayer` 之后）。
