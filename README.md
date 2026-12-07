# KCES2.AbaReadMoreFloder.Plugin

This Plugin is 100% write by GPT-6.2-Sol xhigh

本插件 100% 由 GPT-6.2-Sol xhigh 编写

## English

A BepInEx 5 plugin for KCES2 and CRC3D3

KCES2 only reads the assets and dlc folders under GameData, and does not read subfolders. This plugin allows the game to read the .ct directory table from `GameData` and its subfolders when it starts, and to look for .aba resource packs referenced by the directory table. The .MOD directory at the same level as `CR EditSystem.exe` is also recursively scanned by default.

### Installation and usage

1. Copy `KCES2.AbaReadMoreFloder.Plugin.dll` to `BepInEx\plugins` in the game directory.
2. Place compatible `.ct` catalogs and the `.aba` files they reference in any regular subfolder under `GameData` or the sibling `MOD` folder. Keeping matching files together is recommended.
3. Start KCES2. Restart the game to rescan after adding or removing files.

To use the same parts in CRC3D3 after exporting a character, install the same DLL in CRC3D3's `BepInEx\plugins` as well. CRC3D3 scans the KCES2 installation selected in its launcher when it starts. Restart each game after changing the resource files.

When exporting a character to COM3D2.5, the plugin writes an empty description for referenced part menus that omit one.

After the first KCES2 launch, you can disable scanning of the sibling `MOD` folder by changing the following setting in the linked KCES2 installation's `BepInEx\config\Github.MeidoPromotionAssociation.KCES2.AbaReadMoreFloder.Plugin.cfg`. Both games use this setting. Restart the games to apply the change.

```
[Scan]
ScanModFolder = false
```

`GameData\Mod` is covered by the recursive `GameData` scan. The scan skips nested directory junctions and symbolic links to avoid loops.

### Search order

- For duplicate `.ct` filenames, the game checks `GameData\assets` first, then `GameData\dlc`, and then the `GameData` root. Among the additional locations, `GameData` takes priority over `MOD`, and catalogs within each directory tree are sorted by path.
- For a newly discovered `.ct`, the plugin first looks for its `.aba` in the same folder, then checks the game's original search paths, then searches the indexed subfolders.
- The plugin skips newly discovered catalogs with read errors or missing referenced files and logs the reason in BepInEx.

### FAQ

- **Plugin not working at all** Check `BepInEx\config\BepInEx.cfg` and set `HideManagerGameObject = true`.
- **BepInEx not to load when launching KCES2 from CRC3D3** Check `KCES2\doorstop_config.ini` and set `ignoreDisableSwitch=true`

### Build

Install the .NET SDK and make sure BepInEx 5 is installed in your KCES2 directory.

```powershell
dotnet build -c Release '-p:Kces2Dir=X:\HG\maid\KissCharacterEditSystem'
```

Replace the example path with your game directory. The build output is `KCES2.AbaReadMoreFloder.Plugin\bin\Release\net48\KCES2.AbaReadMoreFloder.Plugin.dll`. You can also run the build from `KCES2.AbaReadMoreFloder.Plugin.slnx`.

## 简体中文

用于 KCES2 和 CRC3D3 的 BepInEx 5 插件。

KCES2 只读取 GameData 下的 assets 以及 dlc 文件夹，且不读取子文件夹，本插件让游戏游戏启动时从 `GameData` 及其子文件夹读取 `.ct` 目录表，并查找目录表引用的 `.aba` 资源包。 `CR EditSystem.exe` 同级的 `MOD` 目录也默认递归扫描。

### 安装与使用

1. 将 `KCES2.AbaReadMoreFloder.Plugin.dll` 放进游戏目录的 `BepInEx\plugins`。
2. 将游戏可识别的 `.ct` 和它引用的 `.aba` 放进 `GameData` 或同级 `MOD` 的任意普通子文件夹。建议把一组文件放在一起。
3. 启动 KCES2。增减文件后重启游戏即可重新扫描。

如果要在导出角色后让 CRC3D3 也能读取这些部件，把同一个 DLL 也放进 CRC3D3 的 `BepInEx\plugins`。CRC3D3 启动时会扫描其启动器所关联的 KCES2 安装目录。增减资源文件后重启两个游戏。

向 COM3D2.5 导出角色时，如果引用部件的菜单缺少说明，插件会把说明按空字符串写入。

首次启动 KCES2 后，在关联的 KCES2 安装目录中修改 `BepInEx\config\Github.MeidoPromotionAssociation.KCES2.AbaReadMoreFloder.Plugin.cfg`，即可关闭同级 `MOD` 的扫描。两款游戏共用这个设置，重启后生效。

```
[Scan]
ScanModFolder = false
```

`GameData\Mod` 属于 `GameData` 的递归扫描范围。扫描会跳过嵌套的目录联接和符号链接，以避免循环。

### 查找顺序

- 游戏原本扫描的 `GameData\assets`、`GameData\dlc` 和 `GameData` 根目录具有同名 `.ct` 的优先权。新增位置中，`GameData` 优先于 `MOD`，每个目录树内按路径排序。
- 新发现的 `.ct` 优先配对同目录里的 `.aba`。找不到时继续使用游戏原有的查找路径，再搜索索引中的子文件夹。
- 新发现的目录表如果无法读取或缺少所引用的文件，插件会跳过该目录表并在 BepInEx 日志中记录原因。

### FAQ 

- **插件完全无法运行**：检查 `BepInEx\config\BepInEx.cfg`，并将 `HideManagerGameObject` 设置为 `true`。
- **通过 CRC3D3 启动 KCES2 时 BepInEx 未加载**：检查 `KCES2\doorstop_config.ini`，并将 `ignoreDisableSwitch` 设置为 `true`。

### 编译

安装 .NET SDK，并确保 KCES2 目录已有 BepInEx 5。

```powershell
dotnet build -c Release '-p:Kces2Dir=X:\HG\maid\KissCharacterEditSystem'
```

将路径替换成自己的游戏目录。输出位于 `KCES2.AbaReadMoreFloder.Plugin\bin\Release\net48\KCES2.AbaReadMoreFloder.Plugin.dll`。也可以直接构建 `KCES2.AbaReadMoreFloder.Plugin.slnx`。
