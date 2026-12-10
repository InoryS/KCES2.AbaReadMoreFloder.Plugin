using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;
using WfSystem.ResourceManagement;

namespace KCES2.AbaReadMoreFloder.Plugin.Scanning;

/// <summary>
/// 一次游戏启动内的扫描结果，负责把目录表与资源包路径对应起来。
/// The scan result for one game launch, mapping catalogs to archive paths.
/// </summary>
internal sealed class ArchiveScan
{
    private readonly ArchiveRoot gameData;
    private readonly ArchiveRoot mod;
    private readonly HashSet<string> originalDirectories;
    private readonly List<string> additionalCatalogPaths = new List<string>();

    /// <summary>
    /// 扫描 GameData 与可选的 MOD 目录树。modRoot 传 null 表示不扫描 MOD。
    /// Scans the GameData tree and optionally the MOD tree; a null modRoot means MOD is not scanned.
    /// </summary>
    internal ArchiveScan(string gameDataRoot, string modRoot, HashSet<string> originalDirectories, ManualLogSource logger)
    {
        this.originalDirectories = originalDirectories;
        gameData = new ArchiveRoot(gameDataRoot, originalDirectories, additionalCatalogPaths, logger);
        if (modRoot != null)
            mod = new ArchiveRoot(modRoot, originalDirectories, additionalCatalogPaths, logger);
    }

    /// <summary>
    /// 扫描中新发现、需要追加给游戏的目录表路径，已按路径排序。GameData 子文件夹在前，MOD 在后，后者优先级更高。
    /// Newly discovered catalogs to append for the game, sorted by path. GameData subfolders come first and MOD last, so MOD has the higher priority.
    /// </summary>
    internal IEnumerable<string> AdditionalCatalogPaths => additionalCatalogPaths;

    /// <summary>
    /// 判断某个目录表路径是否来自 MOD 目录树。
    /// Whether a catalog path comes from the MOD tree.
    /// </summary>
    internal bool IsFromMod(string catalogPath)
    {
        return mod != null && !string.IsNullOrEmpty(catalogPath) && mod.Contains(NormalizePath(catalogPath));
    }

    /// <summary>
    /// 统一分隔符为斜杠并去掉末尾斜杠，让后续比较不受路径书写方式影响。
    /// Normalizes separators to slashes and drops the trailing one so later comparisons are written-path agnostic.
    /// </summary>
    internal static string NormalizePath(string path)
    {
        return path.Replace('\\', '/').TrimEnd('/');
    }

    /// <summary>
    /// 为一个目录表引用的资源包找到实际文件路径。返回 null 表示本次扫描没有立场决定，调用方应回退到游戏原有逻辑。
    /// Resolves the real file path of an archive referenced by a catalog. A null result means this scan declines to decide and the caller falls back to the game's own lookup.
    /// </summary>
    internal string ResolveBundlePath(string gameDataPath, string bundleName, string catalogPath)
    {
        if (string.IsNullOrEmpty(catalogPath) || string.IsNullOrEmpty(bundleName) ||
            !bundleName.EndsWith(".aba", StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(bundleName))
            return null;

        catalogPath = NormalizePath(catalogPath);
        var ownRoot = gameData.Contains(catalogPath) ? gameData : mod;
        if (ownRoot == null || !ownRoot.Contains(catalogPath))
            return null;

        // 新目录表先配同目录里的资源包，这样一组文件可以整体挪动位置。这是最强的一档：同一个 mod 自带的 .ct 与 .aba 必须配对。
        // A new catalog first pairs with the archive in its own folder, the strongest tier: a mod's own .ct and .aba must stay paired.
        var catalogDirectory = Path.GetDirectoryName(catalogPath);
        if (!originalDirectories.Contains(NormalizePath(catalogDirectory)))
        {
            var localPath = NormalizePath(Path.GetFullPath(Path.Combine(catalogDirectory, bundleName)));
            if (ownRoot.Contains(localPath) && File.Exists(localPath))
                return localPath;
        }

        var relativeName = NormalizePath(bundleName);

        // 第二档：MOD 覆盖游戏自带的同名资源包，即使调用方是 GameData 里的目录表。
        // Second tier: MOD overrides a same-named archive shipped with the game, even when the catalog itself lives in GameData.
        var modPath = mod?.FindArchive(relativeName);
        if (!string.IsNullOrEmpty(modPath))
            return modPath;

        // 第三档：本目录树（GameData 子文件夹或 MOD 内部）索引到的资源包。
        // Third tier: an archive indexed inside this tree, either a GameData subfolder or MOD.
        var ownPath = ownRoot.FindArchive(relativeName);
        if (!string.IsNullOrEmpty(ownPath))
            return ownPath;

        // 最后一档：游戏原有的查找路径（assets、dlc、GameData 根目录）。
        // Last tier: the game's own search paths, namely assets, dlc and the GameData root.
        return ResourceLocationMap.GetAssetBundleFileFullPath(gameDataPath, bundleName) ?? string.Empty;
    }
}