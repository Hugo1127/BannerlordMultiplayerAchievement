# lib — 编译引用 DLL

这里存放 `build.ps1` 编译时引用的 `TaleWorlds*.dll`（共 36 个，即服务端
`bin\Win64_Shipping_Server\` 下全部带 `TaleWorlds` 前缀的 DLL 副本），
从 `Mount & Blade II Dedicated Server` 目录复制而来。

有了它们就可以脱离原服务器路径独立编译，也能整个移动 / 复制到别处。

## 注意

- `build.ps1` 会引用本目录下**全部** `*.dll`（按文件名排序），不要在这里放无关 DLL。
- 这里只是编译引用，**不要**把本目录复制进 `Modules\`；部署只需要把
  `bin\<模组名>\` 复制成 `Modules\<模组名>\`。
