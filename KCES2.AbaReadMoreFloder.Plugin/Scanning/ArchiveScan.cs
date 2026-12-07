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
    /// 扫描中新发现、需要追加给游戏的目录表路径，已按路径排序。
    /// Newly discovered catalogs to append for the game, already sorted by path.
    /// </summary>
    internal IEnumerable<string> AdditionalCatalogPaths => additionalCatalogPaths;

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

        // 新目录表先配同目录里的资源包，这样一组文件可以整体挪动位置。
        // A new catalog first pairs with the archive sitting in its own folder, so a file group can be moved as a unit.
        var catalogDirectory = Path.GetDirectoryName(catalogPath);
        if (!originalDirectories.Contains(NormalizePath(catalogDirectory)))
        {
            var localPath = NormalizePath(Path.GetFullPath(Path.Combine(catalogDirectory, bundleName)));
            if (ownRoot.Contains(localPath) && File.Exists(localPath))
                return localPath;
        }

        var originalPath = ResourceLocationMap.GetAssetBundleFileFullPath(gameDataPath, bundleName);
        if (!string.IsNullOrEmpty(originalPath))
            return originalPath;

        var otherRoot = ownRoot == gameData ? mod : gameData;
        var relativeName = NormalizePath(bundleName);
        return ownRoot.FindArchive(relativeName) ?? otherRoot?.FindArchive(relativeName) ?? string.Empty;
    }
}