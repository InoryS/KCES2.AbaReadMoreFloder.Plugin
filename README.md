# KCES2.AbaReadMoreFloder.Plugin

[![GitHub All Releases](https://img.shields.io/github/downloads/MeidoPromotionAssociation/KCES2.AbaReadMoreFloder.Plugin/total.svg)](https://github.com/MeidoPromotionAssociation/KCES2.AbaReadMoreFloder.Plugin/releases)
[![Ask DeepWiki](https://img.shields.io/badge/Ask_DeepWiki-blue)](https://deepwiki.com/MeidoPromotionAssociation/KCES2.AbaReadMoreFloder.Plugin)

This Plugin is 98% write by GPT-6.2-Sol xhigh and DeepSeek-V4.1-Flash-1017 max

本插件 98% 由 GPT-6.2-Sol xhigh 以及 DeepSeek-V4.1-Flash-1017 max 编写

[English](#english) | [简体中文](#简体中文) | [日本語](#日本語)

## English

A BepInEx 5 plugin for KCES2 and CRC3D3

KCES2 only reads the assets and dlc folders under GameData, and does not read subfolders. This plugin allows the game to read the .ct directory table from `GameData` and its subfolders when it starts, and to look for .aba resource packs referenced by the directory table. The `MOD` directory at the same level as `CR EditSystem.exe` is also recursively scanned by default.

### Installation and usage

1. Copy `KCES2.AbaReadMoreFloder.Plugin.dll` to `BepInEx\plugins` in the game directory.
2. Place compatible `.ct` catalogs and the `.aba` files they reference in any regular subfolder under `GameData` or the sibling `MOD` folder. Keeping matching files together is recommended.
3. Start KCES2. Restart the game to rescan after adding or removing files.
4. To change settings in game, you can install the BepInEx 5 version of ConfigurationManager. Its default hotkey is `F1`. [BepInEx.ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager)


To use the same parts in CRC3D3 after exporting a character, install the same DLL in CRC3D3's `BepInEx\plugins` as well. CRC3D3 scans the KCES2 installation selected in its launcher when it starts. Restart each game after changing the resource files.

(When KCES2 and CRC3D3 are linked, CRC3D3 reads files directly from the KCES2 folder; therefore, this plugin must also be installed within CRC3D3. In the case of COM3D2.5, however, KCES2 exports data in an intermediate format and passes it to COM3D2.5, so no plugin installation is required.)

When exporting a character to COM3D2.5, the plugin writes an empty description for referenced part menus that omit one.

After the first KCES2 launch, you can disable scanning of the sibling `MOD` folder by changing the following setting in the linked KCES2 installation's `BepInEx\config\Github.MeidoPromotionAssociation.KCES2.AbaReadMoreFloder.Plugin.cfg`. Both games use this setting. Restart the games to apply the change.

```
[Scan]
ScanModFolder = false
```

`GameData\Mod` is covered by the recursive `GameData` scan. The scan skips nested directory junctions and symbolic links to avoid loops.

### Hot reload

The plugin can apply `.ct` changes while the game is running. Automatic watching is off by default; manual reload is always available once you bind a shortcut.

```
[HotReload]
## Shortcut that rescans the asset folders and applies .ct changes immediately. Empty by default.
# Setting type: KeyboardShortcut
# Default value: 
ReloadKey =

## Watch the asset folders and reload automatically. Off by default.
# Setting type: Boolean
# Default value: false
AutoWatch = false

## Seconds of quiet after the last .ct or .aba change before an automatic reload runs.
# Setting type: Single
# Default value: 1.5
AutoWatchDebounceSeconds = 1.5
```

**Manual reload** takes effect as soon as you bind `ReloadKey`. Set it to something like `F5` or `LeftControl+R`, then press it in game. It works whether or not `AutoWatch` is on, and reports the result to the log.

**Auto watch** only runs when `AutoWatch = true`. Turn it on while you are adding or swapping `.ct` files and turn it off when you are done; every reload drops the parts of a replaced catalog.

- **Replaced catalogs remove their parts from the list.** The game drops every part that comes from a replaced catalog and reads it again from the new `.ct`. A character wearing one of those parts loses it, so save before swapping catalogs.
- **Replaced `.aba` files are reloaded too.** The plugin unloads the affected bundle and drops its cache entry, so the next access reads the new file from disk. Parts already worn by a character disappear at that moment, because their assets belonged to the unloaded bundle.
- **Encrypted catalogs still need a restart.** They are only decrypted during startup, so a hot add would load broken assets; the plugin skips them and writes the reason to the log.
- **A catalog that crashes the game is rolled back.** If applying a catalog throws, the plugin removes it again and remembers it, so the same file is not retried until it is modified.
- **CRC3D3 uses KCES2's settings.** `AutoWatch` and its debounce period are read from the linked KCES2 installation, so one setting controls both games. `ReloadKey` is per game, because each game writes its own config file.

### Search order

Duplicate `.ct` filenames resolve by priority, from highest to lowest:

1. `MOD` floder next to `CR EditSystem.exe`
2. Subfolders of `GameData`
3. The game's own locations, namely `GameData\assets`, then `GameData\dlc`, then the `GameData` root

Only the highest-priority copy of a given `.ct` filename is loaded; the plugin replaces the game's own entry in place rather than adding a second one, and logs every override. Within one priority tier, catalogs are sorted by path.

For the `.aba` an archive references, the order is:

1. An `.aba` sitting in the same folder as the `.ct`, so a mod's own file group stays paired
2. Any same-named `.aba` in `MOD` floder
3. Any same-named `.aba` elsewhere in the same tree
4. The game's own search paths

The plugin skips newly discovered catalogs with read errors or missing referenced files and logs the reason in BepInEx.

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
4. 如果想在游戏内修改配置，可安装适用于 BepInEx 5 的配置管理器，默认用 `F1` 打开。[BepInEx.ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager)

如果要在导出角色后让 CRC3D3 也能读取这些部件，把同一个 DLL 也放进 CRC3D3 的 `BepInEx\plugins`。CRC3D3 启动时会扫描其启动器所关联的 KCES2 安装目录。增减资源文件后重启两个游戏。

(当 KCES2 和 CRC3D3 联动时 CRC3D3 会直接从 KCES2 的文件夹中读取文件，因此需要在 CRC3D3 中也安装本插件；而对于 COM3D2.5 来说 KCES2 会导出中间格式并传递给 COM3D2.5，因为不需要安装插件）

向 COM3D2.5 导出角色时，如果引用部件的菜单缺少说明，插件会把说明按空字符串写入。

首次启动 KCES2 后，在关联的 KCES2 安装目录中修改 `BepInEx\config\Github.MeidoPromotionAssociation.KCES2.AbaReadMoreFloder.Plugin.cfg`，即可关闭同级 `MOD` 的扫描。两款游戏共用这个设置，重启后生效。

```
[Scan]
ScanModFolder = false
```

`GameData\Mod` 属于 `GameData` 的递归扫描范围。扫描会跳过嵌套的目录联接和符号链接，以避免循环。

### 热重载

插件可以在游戏运行中应用 `.ct` 改动。自动监视默认关闭；手动重载只需绑定快捷键即可使用。

```
[HotReload]
## 立即重新扫描资源目录并应用 .ct 改动的快捷键。默认为空。
ReloadKey =

## 监视资源目录并自动重载。默认关闭。
AutoWatch = false

## 最后一次 .ct 或 .aba 变化后静默多少秒才自动重载。
AutoWatchDebounceSeconds = 1.5
```

**手动重载**在绑定 `ReloadKey` 后立即可用。把它设成 `F5` 或 `LeftControl+R` 之类的组合，然后在游戏里按下即可。无论 `AutoWatch` 是否开启都能用，结果会写入日志。

**自动监视**只在 `AutoWatch = true` 时工作。建议在增删或替换 `.ct` 时打开，做完就关掉；每次重载都会让被替换目录表的部件从列表消失。

- **被替换的目录表会让相关部件从列表消失。** 游戏会丢掉该目录表提供的所有部件，再从新 `.ct` 重新读取。正在使用这些部件的角色会丢失它们，替换前请先保存。
- **被替换的 `.aba` 也会重新加载。** 插件会卸载受影响的资源包并清除它的缓存项，下次访问时从磁盘读取新文件。此时角色身上已经穿着的相关部件会消失，因为它们所属的资源包已被卸载。
- **加密目录表仍需重启。** 它们只在启动阶段解密，热添加会加载出坏资源，插件会跳过并在日志中说明原因。
- **会让游戏崩溃的目录表会被回滚。** 应用某张目录表时抛异常，插件会把它移除并记住，同一份文件不再重试，直到文件被修改。
- **CRC3D3 沿用 KCES2 的设置。** `AutoWatch` 及其静默时间读取所链接的 KCES2 安装，一份设置管两个游戏。`ReloadKey` 各游戏独立，因为每个游戏写出自己的配置文件。

### 查找顺序

同名 `.ct` 按优先级从高到低解析：

1. `CR EditSystem.exe` 同级的 `MOD` 文件夹
2. `GameData` 的子文件夹
3. 游戏原本的位置，依次是 `GameData\assets`、`GameData\dlc`、`GameData` 根目录

同一文件名只加载优先级最高的那一份。插件会就地替换游戏原本的条目而不是再加一份，每次覆盖都会写入日志。同一优先级内按路径排序。

目录表引用的 `.aba` 按以下顺序查找：

1. 与 `.ct` 同目录的 `.aba`，保证一个 mod 自带的文件组始终配对
2. `MOD` 文件夹里的任意同名 `.aba`
3. 同一棵目录树里其他位置的同名 `.aba`
4. 游戏原本的查找路径

新发现的目录表如果无法读取或缺少所引用的文件，插件会跳过该目录表并在 BepInEx 日志中记录原因。

### FAQ 

- **插件完全无法运行**：检查 `BepInEx\config\BepInEx.cfg`，并将 `HideManagerGameObject` 设置为 `true`。
- **通过 CRC3D3 启动 KCES2 时 BepInEx 未加载**：检查 `KCES2\doorstop_config.ini`，并将 `ignoreDisableSwitch` 设置为 `true`。

### 编译

安装 .NET SDK，并确保 KCES2 目录已有 BepInEx 5。

```powershell
dotnet build -c Release '-p:Kces2Dir=X:\HG\maid\KissCharacterEditSystem'
```

将路径替换成自己的游戏目录。输出位于 `KCES2.AbaReadMoreFloder.Plugin\bin\Release\net48\KCES2.AbaReadMoreFloder.Plugin.dll`。也可以直接构建 `KCES2.AbaReadMoreFloder.Plugin.slnx`。

## 日本語

KCES2 と CRC3D3 用の BepInEx 5 プラグインです。

KCES2 は GameData 直下の assets と dlc フォルダしか読み込まず、サブフォルダは読み込みません。本プラグインは、ゲーム起動時に `GameData` とそのサブフォルダから `.ct` カタログを読み込み、カタログが参照する `.aba` リソースパッケージを探せるようにします。`CR EditSystem.exe` と同じ階層にある `MOD` フォルダも既定で再帰的にスキャンします。

### インストールと使い方

1. `KCES2.AbaReadMoreFloder.Plugin.dll` をゲームフォルダの `BepInEx\plugins` に入れます。
2. ゲームが認識できる `.ct` と、それが参照する `.aba` を `GameData` または同じ階層の `MOD` 以下の任意の通常サブフォルダに置きます。1 組のファイルは同じフォルダにまとめることをおすすめします。
3. KCES2 を起動します。ファイルを追加・削除した後は、ゲームを再起動すれば再スキャンされます。
4. ゲーム内で設定を変更したい場合は、BepInEx 5 対応の設定マネージャーを導入してください。既定では `F1` で開きます。[BepInEx.ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager)

エクスポートしたキャラクターを CRC3D3 でも使いたい場合は、同じ DLL を CRC3D3 の `BepInEx\plugins` にも入れてください。CRC3D3 は起動時に、ランチャーで関連付けた KCES2 のインストール先をスキャンします。リソースファイルを追加・削除した後は、両方のゲームを再起動してください。

（KCES2 と CRC3D3 が連動している場合、CRC3D3 は KCES2 のフォルダから直接ファイルを読み込むため、CRC3D3 側にも本プラグインが必要です。一方 COM3D2.5 の場合、KCES2 は中間形式でエクスポートして COM3D2.5 に渡すため、プラグインのインストールは不要です）

COM3D2.5 へキャラクターをエクスポートする際、参照しているパーツのメニューに説明が無い場合は、空文字列として書き込みます。

初回の KCES2 起動後、関連付けた KCES2 のインストール先にある `BepInEx\config\Github.MeidoPromotionAssociation.KCES2.AbaReadMoreFloder.Plugin.cfg` を編集すると、同じ階層の `MOD` のスキャンを無効にできます。この設定は 2 つのゲームで共有され、再起動後に反映されます。

```
[Scan]
ScanModFolder = false
```

`GameData\Mod` は `GameData` の再帰スキャンの対象に含まれます。スキャンはループを避けるため、入れ子になったディレクトリジャンクションとシンボリックリンクをスキップします。

### ホットリロード

プラグインはゲーム実行中に `.ct` の変更を適用できます。自動監視は既定でオフです。手動リロードはショートカットを割り当てるだけで使えます。

```
[HotReload]
## リソースフォルダを再スキャンし、.ct の変更を即座に適用するショートカット。既定では空。
ReloadKey =

## リソースフォルダを監視して自動的にリロードする。既定ではオフ。
AutoWatch = false

## 最後の .ct または .aba の変更から何秒静かになったら自動リロードするか。
AutoWatchDebounceSeconds = 1.5
```

**手動リロード**は `ReloadKey` を設定すればすぐに使えます。`F5` や `LeftControl+R` などに設定し、ゲーム内で押してください。`AutoWatch` のオン・オフに関係なく動作し、結果はログに出力されます。

**自動監視**は `AutoWatch = true` のときだけ動作します。`.ct` を追加・置き換えしている間だけオンにし、終わったらオフにすることをおすすめします。リロードのたびに、置き換えたカタログのパーツは一覧から消えます。

- **置き換えたカタログのパーツは一覧から消えます。** ゲームはそのカタログが提供していたパーツをすべて破棄し、新しい `.ct` から読み直します。それらのパーツを着用しているキャラクターはパーツを失うため、カタログを置き換える前にセーブしてください。
- **置き換えた `.aba` も再読み込みされます。** プラグインは影響を受けたバンドルをアンロードしてキャッシュ項目を削除するため、次にアクセスしたときにディスクから新しいファイルを読み込みます。その時点で、キャラクターが着用中の該当パーツは消えます（アンロードされたバンドルに属しているため）。
- **暗号化されたカタログは引き続き再起動が必要です。** 復号は起動時にしか行われないため、ホットで追加すると壊れたリソースが読み込まれます。プラグインはそれをスキップし、理由をログに書き出します。
- **ゲームをクラッシュさせるカタログはロールバックされます。** カタログの適用中に例外が発生すると、プラグインはそのカタログを再び取り除き、記憶します。同じファイルは変更されるまで再試行されません。
- **CRC3D3 は KCES2 の設定を引き継ぎます。** `AutoWatch` とその待機時間は関連付けた KCES2 のインストール先から読み込むため、1 つの設定で両方のゲームを制御できます。`ReloadKey` はゲームごとに独立しています（各ゲームが独自の設定ファイルを書き出すため）。

### 検索順序

同名の `.ct` は優先度の高い順に解決されます：

1. `CR EditSystem.exe` と同じ階層の `MOD` フォルダ
2. `GameData` のサブフォルダ
3. ゲーム本来の場所（`GameData\assets`、`GameData\dlc`、`GameData` 直下の順）

同じファイル名では、優先度が最も高いものだけが読み込まれます。プラグインはゲーム本来のエントリを追加するのではなくその場で置き換え、上書きのたびにログを出力します。同じ優先度の中ではパス順に並びます。

カタログが参照する `.aba` は次の順序で検索されます：

1. `.ct` と同じフォルダにある `.aba`（MOD が持つファイル群を必ずペアにするため）
2. `MOD` フォルダ内の同名 `.aba`
3. 同じディレクトリツリー内の別の場所にある同名 `.aba`
4. ゲーム本来の検索パス

新しく見つかったカタログが読み込めない場合や、参照しているファイルが見つからない場合、プラグインはそのカタログをスキップし、BepInEx のログに理由を記録します。

### FAQ

- **プラグインがまったく動作しない**：`BepInEx\config\BepInEx.cfg` を確認し、`HideManagerGameObject` を `true` にしてください。
- **CRC3D3 から KCES2 を起動すると BepInEx が読み込まれない**：`KCES2\doorstop_config.ini` を確認し、`ignoreDisableSwitch` を `true` にしてください。

### ビルド

.NET SDK をインストールし、KCES2 のフォルダに BepInEx 5 が入っていることを確認してください。

```powershell
dotnet build -c Release '-p:Kces2Dir=X:\HG\maid\KissCharacterEditSystem'
```

パスはご自身のゲームフォルダに置き換えてください。出力は `KCES2.AbaReadMoreFloder.Plugin\bin\Release\net48\KCES2.AbaReadMoreFloder.Plugin.dll` です。`KCES2.AbaReadMoreFloder.Plugin.slnx` から直接ビルドすることもできます。

<br>
<br>
<br>
<br>
<br>
<br>

---

<br>
<br>
<br>
<br>
<br>
<br>

# KISS Rule

[KISS](https://www.kisskiss.tv/) is the company/brand that makes these games.

*This Project is not owned or endorsed by KISS.

*This MOD is outside the scope of KISS's customer support.

*KISS will take no responsibility for any problems incurred while using this MOD. 

*KISS cannot be held responsible for any problems that may arise when using MODs.

*If any problem occurs, please do not contact KISS.

```
KISS 規約
配布する場合は、利用者が目にする箇所に以下の記述を追記して下さい。

・原作がMOD作成者にある場合、又は、原作が「カスタムメイド3D2」のみに存在する内部データの場合、又は、原作が「カスタムメイド3D2」と「カスタムオーダーメイド3D2」の両方に存在する内部データの場合。
※MODはKISSサポート対象外です。
※MODを利用するに当たり、問題が発生してもKISSは一切の責任を負いかねます。
※「カスタムメイド3D2」か「カスタムオーダーメイド3D2」か「CR EditSystem」（KCES以降を含む）か「カスタムロマンスシティ3D3」を購入されている方のみが利用できます。
※「カスタムメイド3D2」か「カスタムオーダーメイド3D2」か「CR EditSystem」（KCES以降を含む）か「カスタムロマンスシティ3D3」上で表示する目的以外の利用は禁止します。
※これらの事項は https://kisskiss.tv/kiss/diary.php?no=558 を優先します。

・原作が「カスタムオーダーメイド3D2(GP01含む)」の内部データのみにある場合。
※MODはKISSサポート対象外です。
※MODを利用するに当たり、問題が発生してもKISSは一切の責任を負いかねます。
※「カスタムオーダーメイド3D2」か「CR EditSystem」（KCES以降を含む）か「カスタムロマンスシティ3D3」を購入されている方のみが利用できます。
※「カスタムオーダーメイド3D2」か「CR EditSystem」（KCES以降を含む）か「カスタムロマンスシティ3D3」上で表示する目的以外の利用は禁止します。
※「カスタムメイド3D2」上では利用しないで下さい。
※これらの事項は https://kisskiss.tv/kiss/diary.php?no=558 を優先します。

・原作が「CR EditSystem」（KCES以降を含む。「カスタムオーダーメイド3D2.5＋KCES2」を含む）の内部データのみにある場合。
※MODはKISSサポート対象外です。
※MODを利用するに当たり、問題が発生してもKISSは一切の責任を負いかねます。
※「CR EditSystem」（KCES以降を含む）を購入されている方のみが利用できます。
※「CR EditSystem」（KCES以降を含む）上で表示する目的以外の利用は禁止します。
※「カスタムメイド3D2」「カスタムオーダーメイド3D2」「カスタムロマンスシティ3D3」上では利用しないで下さい。
※同じKCES2であっても、「カスタムロマンスシティ3D3」に搭載のKCES2上では利用しないで下さい。
※これらの事項は https://kisskiss.tv/kiss/diary.php?no=558 を優先します。

・原作が「カスタムロマンスシティ3D3」（搭載のKCES2を含む）の内部データのみにある場合。
※MODはKISSサポート対象外です。
※MODを利用するに当たり、問題が発生してもKISSは一切の責任を負いかねます。
※「カスタムロマンスシティ3D3」を購入されている方のみが利用できます。
※「カスタムロマンスシティ3D3」上で表示する目的以外の利用は禁止します。
※「カスタムメイド3D2」「カスタムオーダーメイド3D2」「CR EditSystem」（KCES以降を含む）上では利用しないで下さい。
※同じKCES2であっても、「カスタムオーダーメイド3D2.5＋KCES2」上では利用しないで下さい。
※これらの事項は https://kisskiss.tv/kiss/diary.php?no=558 を優先します。
```
