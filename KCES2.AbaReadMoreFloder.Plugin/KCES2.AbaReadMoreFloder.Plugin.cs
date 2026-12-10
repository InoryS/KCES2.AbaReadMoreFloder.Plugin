using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using KCES2.AbaReadMoreFloder.Plugin.Hooks;
using KCES2.AbaReadMoreFloder.Plugin.HotReload;
using UnityEngine;

namespace KCES2.AbaReadMoreFloder.Plugin;

/// <summary>
/// 让 KCES2 与 CRC3D3 递归读取 GameData 子目录中的 .ct 目录表，并额外扫描同级 MOD 目录。
/// Lets KCES2 and CRC3D3 read .ct catalogs from GameData subfolders recursively and scan the sibling MOD folder.
/// </summary>
[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInProcess("CR EditSystem.exe")]
[BepInProcess("CRC 3D 3.exe")]
public sealed class AbaReadMoreFloder : BaseUnityPlugin
{
    /// <summary>
    /// 插件唯一标识，同时用作 Harmony 实例名和配置文件名。
    /// The plugin GUID, also used as the Harmony instance id and the configuration file name.
    /// </summary>
    public const string PluginGuid = "Github.InoryS.KCES2.AbaReadMoreFloder.Plugin";

    /// <summary>
    /// 插件显示名称。
    /// The display name of the plugin.
    /// </summary>
    public const string PluginName = "KCES2 Aba Read More Folders";

    /// <summary>
    /// 插件版本号。csproj 用正则从这里读取版本，不要在别处重复写。
    /// The plugin version. The csproj reads it from this constant, so do not repeat it anywhere else.
    /// </summary>
    public const string PluginVersion = "1.3.0";

    /// <summary>
    /// 当前进程是否为 CRC3D3。CRC3D3 的 GameData 根目录要从它链接的 KCES2 安装中读取。
    /// Whether the current process is CRC3D3, whose GameData root comes from the KCES2 installation it links.
    /// </summary>
    private static bool IsCrc => string.Equals(Paths.ProcessName, "CRC 3D 3", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 手动重载快捷键。默认未绑定，玩家在配置里自己设定后才会生效。
    /// The manual reload shortcut. Unbound by default, so it only works after the player assigns one in the config.
    /// </summary>
    private ConfigEntry<KeyboardShortcut> reloadKey;

    /// <summary>
    /// 装配 Harmony 补丁。目录表补丁失败时撤销全部改动，避免游戏只替换了一半的加载逻辑。
    /// Applies the Harmony patches. A failure unpaches everything so the game never runs half-patched.
    /// </summary>
    private void Awake()
    {
        // 快捷键只在当前进程的配置文件里绑定，两个游戏各配各的。
        // The shortcut is bound in the current process's own config, so each game keeps its own.
        reloadKey = Config.Bind("HotReload", "ReloadKey", KeyboardShortcut.Empty,
            "Shortcut that rescans the asset folders and applies .ct changes immediately. Empty by default: " +
            "set it like F5 or LeftControl+R, then press it in game. Manual reload works even when AutoWatch is off.");

        var harmony = new Harmony(PluginGuid);
        try
        {
            CatalogPatches.Apply(harmony, Paths.GameRootPath, CreateScanModFolderSetting(), Logger, IsCrc);
        }
        catch (Exception ex)
        {
            harmony.UnpatchSelf();
            Logger.LogError($"Could not patch the catalog loader: {ex}");
        }

        HotReloadManager.Apply(kcesRoot => ReadAutoWatch(kcesRoot), kcesRoot => ReadDebounceSeconds(kcesRoot), Logger);

        // 明确告诉玩家快捷键的当前状态，否则按了没反应会误以为功能失效。
        // State the shortcut's current value, otherwise a missing reaction looks like a broken feature.
        if (reloadKey.Value.MainKey == KeyCode.None)
            Logger.LogInfo("Manual reload shortcut is unbound. Set HotReload/ReloadKey in the config file to use it.");
        else
            Logger.LogInfo($"Manual reload shortcut is bound to {reloadKey.Value}.");

        if (!IsCrc)
            ComExportPatch.Apply(PluginGuid, Logger);
    }

    /// <summary>
    /// 每帧检查热重载：先看快捷键，再让自动监视判断是否该重建。
    /// Checks hot reload every frame: the shortcut first, then auto watch deciding whether a rebuild is due.
    /// </summary>
    private void Update()
    {
        if (reloadKey != null && reloadKey.Value.MainKey != KeyCode.None && reloadKey.Value.IsDown())
        {
            Logger.LogInfo($"Reload requested by the {reloadKey.Value} shortcut.");
            HotReloadManager.ReloadNow();
        }

        HotReloadManager.Tick();
    }

    /// <summary>
    /// 关闭游戏时停止监视，避免退出过程中仍触发重建。
    /// Stops watching on shutdown so a rebuild cannot fire while the game is tearing down.
    /// </summary>
    private void OnDestroy()
    {
        HotReloadManager.Shutdown();
    }

    /// <summary>
    /// 构造判断是否扫描 MOD 目录的委托。KCES2 使用自己的配置项，CRC3D3 读取所链接 KCES2 安装中的配置。
    /// Builds the predicate for MOD-folder scanning; KCES2 uses its own entry, CRC3D3 reads the linked installation's config.
    /// </summary>
    private Func<string, bool> CreateScanModFolderSetting()
    {
        if (IsCrc)
            return kcesRoot => ReadScanModSetting(Path.Combine(kcesRoot, "BepInEx", "config"), Logger);

        // 默认开启，保持旧行为；升级用户已有配置文件里的值会覆盖这个默认值。
        // Enabled by default to keep the old behaviour; an existing config value overrides this default.
        var scanMod = Config.Bind("Scan", "ScanModFolder", true,
            "Scan the MOD folder next to CR EditSystem.exe and all its subfolders. Restart KCES2 and CRC 3D 3 to apply changes.");
        return _ => scanMod.Value;
    }

    /// <summary>
    /// 读取自动监视开关。KCES2 读自己的配置项并写出默认值，CRC3D3 只读所链接安装的配置，默认关闭。
    /// Reads the auto watch switch. KCES2 reads its own entry and writes the default; CRC3D3 only reads the linked install's config and defaults to off.
    /// </summary>
    private bool ReadAutoWatch(string kcesRoot)
    {
        if (IsCrc)
            return ReadConfigValue(ConfigDirectory(kcesRoot), "HotReload", "AutoWatch", false, Logger);

        // 必须是 false：BepInEx 加载插件时已经建好配置文件，不能再用文件是否存在来推断默认值。
        // Must stay false: BepInEx has already created the config file by now, so file existence cannot imply the default.
        return Config.Bind("HotReload", "AutoWatch", false,
            "Watch the asset folders and reload automatically once changes have been quiet for AutoWatchDebounceSeconds. " +
            "Off by default; turn it on only while adding or swapping .ct files, since every reload drops the parts of a replaced catalog.")
            .Value;
    }

    /// <summary>
    /// 读取重建前的静默秒数。KCES2 读自己的配置项，CRC3D3 只读所链接安装的配置。
    /// Reads the quiet period before a rebuild. KCES2 reads its own entry; CRC3D3 only reads the linked install's config.
    /// </summary>
    private double ReadDebounceSeconds(string kcesRoot)
    {
        if (IsCrc)
            return ReadConfigValue(ConfigDirectory(kcesRoot), "HotReload", "AutoWatchDebounceSeconds", 10f, Logger);

        var debounce = Config.Bind("HotReload", "AutoWatchDebounceSeconds", 10f,
            new ConfigDescription(
                "Seconds of quiet after the last .ct or .aba change before an automatic reload runs. Ignored when AutoWatch is false.",
                new AcceptableValueRange<float>(0.2f, 30f)));
        return debounce.Value;
    }

    /// <summary>
    /// 拼出某个安装的配置目录。
    /// Builds the config directory of one installation.
    /// </summary>
    private static string ConfigDirectory(string kcesRoot)
    {
        return Path.Combine(kcesRoot, "BepInEx", "config");
    }

    /// <summary>
    /// 从指定目录的插件配置里读取一个布尔键，不创建也不写出文件。文件或键缺失时返回 fallback。
    /// Reads one boolean key from the plugin config in the given directory without creating or writing files, returning fallback when the file or key is absent.
    /// </summary>
    private static bool ReadConfigValue(string configDirectory, string section, string key, bool fallback, ManualLogSource log)
    {
        var config = OpenConfig(configDirectory, log);
        return config == null ? fallback : config.Bind(section, key, fallback).Value;
    }

    /// <summary>
    /// 从指定目录的插件配置里读取一个浮点键，不创建也不写出文件。文件或键缺失时返回 fallback。
    /// Reads one float key from the plugin config in the given directory without creating or writing files, returning fallback when the file or key is absent.
    /// </summary>
    private static double ReadConfigValue(string configDirectory, string section, string key, float fallback, ManualLogSource log)
    {
        var config = OpenConfig(configDirectory, log);
        return config == null ? fallback : config.Bind(section, key, fallback).Value;
    }

    /// <summary>
    /// 以只读方式打开插件配置，找不到文件时返回 null。SaveOnConfigSet 关闭，避免这次读取写出文件。
    /// Opens the plugin config read-only, returning null when no file exists. SaveOnConfigSet is off so this read never writes the file.
    /// </summary>
    private static ConfigFile OpenConfig(string configDirectory, ManualLogSource log)
    {
        string path = Path.Combine(configDirectory, PluginGuid + ".cfg");
        if (!File.Exists(path))
            return null;

        try
        {
            return new ConfigFile(path, false) { SaveOnConfigSet = false };
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            log.LogWarning($"Could not read '{path}': {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 只读取指定目录里的 ScanModFolder，不创建也不写出文件。读不到时按开启处理。
    /// Reads ScanModFolder from the given directory without creating or writing any file, defaulting to enabled when unreadable.
    /// </summary>
    private static bool ReadScanModSetting(string configDirectory, ManualLogSource log)
    {
        return ReadConfigValue(configDirectory, "Scan", "ScanModFolder", true, log);
    }
}