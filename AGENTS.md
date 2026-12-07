KCES2.AbaReadMoreFloder.Plugin (NET) 是 KISS 品牌游戏 KCES2（KissCharacterEditSystem）和 CRC3D3（CRC 3D 3）共用的 BepInEx 5 插件。

游戏原本只读取 `GameData\assets`、`GameData\dlc` 和 `GameData` 根目录，且不递归子文件夹。本插件在目录表加载阶段介入，让子文件夹里的 `.ct` 目录表也能被发现，并让游戏能定位这些目录表引用的 `.aba` 资源包。`CR EditSystem.exe` 同级的 `MOD` 目录默认一并递归扫描。

模块划分：

- `Hooks/` 存放 Harmony 补丁。`CatalogPatches` 负责目录表发现与资源包解析，是插件的核心；`ComExportPatch` 只在 KCES2 生效，修正导出 COM3D2.5 角色时的部件说明写入。
- `Scanning/` 存放纯扫描逻辑，不依赖 Harmony。`ArchiveScan` 代表一次启动的扫描结果，`ArchiveRoot` 索引单棵目录树。
- `KCES2.AbaReadMoreFloder.Plugin.cs` 是插件入口与唯一的版本号来源。

CRC3D3 不自己构造资源根目录，而是从启动器所链接的 KCES2 安装里读取，因此两个游戏装同一个 DLL，配置也共用 KCES2 安装下的那一份。

所有函数都需要有注释，中英双语，先中文再英文
```
/// <summary>
/// 中文
/// 英文
/// </summary>
```

游戏代码在 "X:\反编译"