using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using KCES2.AbaReadMoreFloder.Plugin.Hooks;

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
    public const string PluginGuid = "Github.MeidoPromotionAssociation.KCES2.AbaReadMoreFloder.Plugin";

    /// <summary>
    /// 插件显示名称。
    /// The display name of the plugin.
    /// </summary>
    public const string PluginName = "KCES2 Aba Read More Folders";

    /// <summary>
    /// 插件版本号。csproj 用正则从这里读取版本，不要在别处重复写。
    /// The plugin version. The csproj reads it from this constant, so do not repeat it anywhere else.
    /// </summary>
    public const string PluginVersion = "1.1.1";

    /// <summary>
    /// 旧版插件标识，用于读取改名前的配置文件。
    /// The legacy plugin GUID, used to read the configuration file written before the rename.
    /// </summary>
    private const string LegacyPluginGuid = "com.meidopromotionassociation.kces2.abareadmorefolder";

    /// <summary>
    /// 当前进程是否为 CRC3D3。CRC3D3 的 GameData 根目录要从它链接的 KCES2 安装中读取。
    /// Whether the current process is CRC3D3, whose GameData root comes from the KCES2 installation it links.
    /// </summary>
    private static bool IsCrc => string.Equals(Paths.ProcessName, "CRC 3D 3", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 装配 Harmony 补丁。目录表补丁失败时撤销全部改动，避免游戏只替换了一半的加载逻辑。
    /// Applies the Harmony patches. A failure unpaches everything so the game never runs half-patched.
    /// </summary>
    private void Awake()
    {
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

        if (!IsCrc)
            ComExportPatch.Apply(PluginGuid, Logger);
    }

    /// <summary>
    /// 构造判断是否扫描 MOD 目录的委托。KCES2 使用自己的配置项，CRC3D3 读取所链接 KCES2 安装中的配置。
    /// Builds the predicate for MOD-folder scanning; KCES2 uses its own entry, CRC3D3 reads the linked installation's config.
    /// </summary>
    private Func<string, bool> CreateScanModFolderSetting()
    {
        if (IsCrc)
            return kcesRoot => ReadScanModSetting(Path.Combine(kcesRoot, "BepInEx", "config"), Logger);

        // 首次启动时配置项还不存在，先看同目录的旧配置文件，避免把用户原来的设置重置成默认值。
        // On the first launch the entry does not exist yet, so consult the sibling legacy file instead of resetting the user's choice.
        bool defaultScanMod = File.Exists(Config.ConfigFilePath) || ReadScanModSetting(Paths.ConfigPath, Logger);
        var scanMod = Config.Bind("Scan", "ScanModFolder", defaultScanMod,
            "Scan the MOD folder next to CR EditSystem.exe and all its subfolders. Restart KCES2 and CRC 3D 3 to apply changes.");
        return _ => scanMod.Value;
    }

    /// <summary>
    /// 只读取指定目录里的 ScanModFolder，不创建也不写出文件。读不到时按开启处理。
    /// Reads ScanModFolder from the given directory without creating or writing any file, defaulting to enabled when unreadable.
    /// </summary>
    private static bool ReadScanModSetting(string configDirectory, ManualLogSource log)
    {
        string path = Path.Combine(configDirectory, PluginGuid + ".cfg");
        if (!File.Exists(path))
            path = Path.Combine(configDirectory, LegacyPluginGuid + ".cfg");

        if (!File.Exists(path))
            return true;

        try
        {
            var config = new ConfigFile(path, false) { SaveOnConfigSet = false };
            return config.Bind("Scan", "ScanModFolder", true).Value;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            log.LogWarning($"Could not read '{path}': {ex.Message}");
            return true;
        }
    }
}