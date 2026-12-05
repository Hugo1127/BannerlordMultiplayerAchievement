# BannerlordMultiplayerAchievement

骑马与砍杀 2：霸主（Bannerlord）**多人服务端**模组集合。全部模组版本 **v1.0.0**。

每个模组是一个独立可编译、可单独部署的目录，结构和游戏原生模块一致：`src/<模组>/src/`
下放 `SubModule.xml`、`*.cs` 源码与运行时配置，`build.ps1` 负责编译打包到 `bin/<模组>/`。

## 模组

| 模组 | 作用 |
| --- | --- |
| [ChargeTweaks](src/ChargeTweaks/README.md) | 放大真人骑手骑马撞人的伤害，带每秒次数上限 |
| [LifestealTweaks](src/LifestealTweaks/README.md) | 真人造成伤害时按倍率给自己回血 |
| [MountedArcheryTweaks](src/MountedArcheryTweaks/README.md) | 加强真人骑马射箭（伤害 / 散布 / 拉弓 / 骑乘惩罚） |
| [WarmupBotsTweaks](src/WarmupBotsTweaks/README.md) | 领军模式热身期补兵 + 刷兵落点分散 |

四个模组都是 `ModuleCategory=Server`，只装服务端，客户端不需要安装。互不冲突，可同时启用：

- `ChargeTweaks` 换 `AgentApplyDamageModel`；
- `MountedArcheryTweaks` 换 `AgentStatCalculateModel`；
- `LifestealTweaks` 只挂 `MissionBehavior` 监听 `OnScoreHit`；
- `WarmupBotsTweaks` 不替换任何模型，也不使用 Harmony。

## 目录

```
src/<模组>/build.ps1   编译脚本，产物输出到 bin/<模组>/
src/<模组>/README.md   该模组的配置项与实现说明
src/<模组>/src/        SubModule.xml、*.cs 源码、运行时配置 xml
bin/<模组>/            编译产物，整个复制成服务端 Modules/<模组>/
lib/                   编译引用的 TaleWorlds*.dll（36 个）
docs/                  开服教程、服务器参数手册、配置示例
```

## 编译

### 环境要求

编译只需要 .NET SDK 和 .NET 8 运行时，不需要 Visual Studio，也没有 `.csproj` / NuGet 还原：

- Windows + PowerShell 5.1 或 PowerShell 7+；
- **.NET SDK**：提供 Roslyn 编译器 `sdk\<版本>\Roslyn\bincore\csc.dll`，8.0 及以上均可
  （脚本取 `sdk\` 下版本号最大的那个）；
- **.NET 8 共享运行时**：编译引用来自 `shared\Microsoft.NETCore.App\8.0.x\`，**必须存在 8.0.x**，
  装了 9/10/11 也不能代替。

先确认环境：

```powershell
dotnet --version
dotnet --list-sdks            # 至少要有一行，例如 8.0.404
dotnet --list-runtimes        # 必须有一行 Microsoft.NETCore.App 8.0.x
```

`lib\` 里的 `TaleWorlds*.dll` 和服务端版本对应，换了服务端版本要重新同步（见下面的 `-SyncLib`）。

脚本直接用 `csc.dll` 编译（`-nostdlib`），引用集 = `shared\Microsoft.NETCore.App\8.0.x` 里的
`System.*.dll` 等基础程序集 + `lib\` 下全部 `*.dll`。因此目标 API 面是 .NET 8，
不能用 9/10 才有的 API。

### 首次编译：同步引用 DLL

```powershell
.\src\ChargeTweaks\build.ps1 -SyncLib
```

`-SyncLib` 会从服务端 `bin\Win64_Shipping_Server\` 把全部 `TaleWorlds*.dll` 复制到仓库根 `lib\`，
之后就可以脱离服务端目录独立编译。与已有文件大小和修改时间都相同的会跳过，反复执行不会重复拷贝。

默认去 `<仓库上一级目录>\bin\Win64_Shipping_Server`（仓库和专用服务端目录并列时的布局），
不在这里就用 `-ServerBin` 指定。`lib\` 为空时脚本会自动同步一次，所以首次编译不写 `-SyncLib` 也能过。

### 之后每次编译

```powershell
.\src\ChargeTweaks\build.ps1
```

直接用 `lib\` 里已有的 DLL 编译。四个模组一起编译：

```powershell
'ChargeTweaks','LifestealTweaks','MountedArcheryTweaks','WarmupBotsTweaks' |
    ForEach-Object { .\src\$_\build.ps1 }
```

每个模组目录下都是同款 `build.ps1`，参数完全一致：

| 参数 | 默认 | 作用 |
| --- | --- | --- |
| `-SyncLib` | 关 | 从服务端 bin 同步 `TaleWorlds*.dll` 到 `lib\`；`lib\` 为空时自动启用 |
| `-ServerBin` | `<仓库上一级目录>\bin\Win64_Shipping_Server` | 服务端 bin 目录的路径。**传了非空值就等于隐含 `-SyncLib`**（会重新同步 `lib\`） |
| `-DotnetRoot` | 依次探测 `%DOTNET_ROOT%`、PATH 里的 `dotnet`、`%ProgramFiles%\dotnet`、`%ProgramFiles(x86)%\dotnet`、`%LOCALAPPDATA%\Microsoft\dotnet` | .NET SDK 根目录（含 `sdk\`、`shared\`、`dotnet.exe`），取第一个存在 `sdk\` 的 |
| `-DotnetRuntimeVersion` | 最大的 `8.0.*` | 指定 `shared\Microsoft.NETCore.App\` 下具体的 8.0.x 目录名，例如 `8.0.11`；不接受 9/10/11 |

例子：

```powershell
# 服务端不在默认位置
.\src\ChargeTweaks\build.ps1 -ServerBin "D:\Games\Mount & Blade II Dedicated Server\bin\Win64_Shipping_Server"

# 机器上装了多个运行时，固定用 8.0.11 编译
.\src\ChargeTweaks\build.ps1 -DotnetRuntimeVersion 8.0.11

# dotnet 不在 PATH，也没有装到默认目录
.\src\ChargeTweaks\build.ps1 -DotnetRoot "E:\tools\dotnet"
```

### 编译输出

每次编译会先清空 `bin\<模组名>\` 再重新生成，控制台会打印（以 `ChargeTweaks` 为例，
`refs` 的数量随运行时版本变化）：

```
module     : D:\Project\BannerlordMultiplayerAchievement\bin\ChargeTweaks
payload    : 2 file(s) from src
sources    : 3 *.cs
dotnet     : C:\Program Files\dotnet
runtime    : 8.0.3
refs       : 198
dll        : ...\bin\ChargeTweaks\bin\Win64_Shipping_Server\ChargeTweaks.dll
```

`src\` 下除 `*.cs` 以外的文件（`SubModule.xml`、`*_config.xml` 等）会原样复制进产物。

### 常见报错

| 报错 | 原因 / 处理 |
| --- | --- |
| `Server bin folder not found` | 服务端不在默认位置，用 `-ServerBin` 指定 |
| `No .NET 8 runtime found` | 缺 .NET 8 共享运行时，装 .NET 8（`-DotnetRuntimeVersion` 只能选 8.0.x，救不了缺 8.0 的情况） |
| `dotnet SDK not found` / `Roslyn csc.dll not found` | 没装 SDK 或不在常规位置，装 .NET SDK 或用 `-DotnetRoot` 指定 |
| `No reference DLLs in lib` | `lib\` 为空，用 `-SyncLib` 或 `-ServerBin` 同步 |

## 部署

把 `bin\<模组名>\` 整个复制到服务端 `Modules\<模组名>\`，再把模组名加进 `_MODULES_`
（放在 `Multiplayer` 之后），例如：

```
_MODULES_*Native*Multiplayer*ChargeTweaks*LifestealTweaks*_MODULES_
```

配置改动只需重启服务器，不用重新编译。

## 文档

- [docs/开服基础教程.md](docs/开服基础教程.md) — 从零开一个联机服务器
- [docs/服务器参数手册.md](docs/服务器参数手册.md) — 启动参数与服务器选项
- [lib/README.md](lib/README.md) — 编译引用 DLL 的来源与注意事项
