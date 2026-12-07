using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;

namespace KCES2.AbaReadMoreFloder.Plugin.Scanning;

/// <summary>
/// 递归索引一棵资源目录树，记录 .aba 文件名到实际路径的映射，并收集可追加的 .ct 目录表。
/// Recursively indexes one asset tree, mapping .aba file names to their real paths and collecting additional .ct catalogs.
/// </summary>
internal sealed class ArchiveRoot
{
    private readonly string pathPrefix;
    private readonly Dictionary<string, List<string>> archives = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 扫描指定的目录树。目录不存在时静默返回空索引，交给调用方按"找不到"处理。
    /// Scans the given tree. A missing directory yields an empty index so the caller can treat it as "not found".
    /// </summary>
    internal ArchiveRoot(
        string root, HashSet<string> originalDirectories, List<string> additionalCatalogs, ManualLogSource logger)
    {
        pathPrefix = ArchiveScan.NormalizePath(root) + "/";
        if (!Directory.Exists(root))
            return;

        var catalogs = new List<string>();
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(root));
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            try
            {
                // 游戏原本就会扫描的目录不再重复收集 .ct，只登记其中的 .aba。
                // Directories the game already scans only contribute .aba files, never duplicate .ct catalogs.
                bool findCatalogs = !originalDirectories.Contains(ArchiveScan.NormalizePath(directory.FullName));
                foreach (var entry in directory.EnumerateFileSystemInfos())
                {
                    if (entry is DirectoryInfo child)
                    {
                        // 跳过目录联接与符号链接，避免扫描陷入循环。
                        // Skip junctions and symbolic links so the scan cannot loop.
                        if ((child.Attributes & FileAttributes.ReparsePoint) == 0)
                            pending.Push(child);
                    }
                    else if (entry.Extension.Equals(".aba", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!archives.TryGetValue(entry.Name, out var paths))
                        {
                            paths = new List<string>();
                            archives.Add(entry.Name, paths);
                        }

                        paths.Add(ArchiveScan.NormalizePath(entry.FullName));
                    }
                    else if (findCatalogs && entry.Extension.Equals(".ct", StringComparison.OrdinalIgnoreCase))
                    {
                        catalogs.Add(ArchiveScan.NormalizePath(entry.FullName));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                logger.LogWarning($"Could not scan '{directory.FullName}': {ex.Message}");
            }
        }

        catalogs.Sort(StringComparer.OrdinalIgnoreCase);
        additionalCatalogs.AddRange(catalogs);
        foreach (var paths in archives.Values)
        {
            if (paths.Count > 1)
                paths.Sort(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// 判断某个规范化路径是否位于本目录树内。
    /// Whether a normalized path belongs to this tree.
    /// </summary>
    internal bool Contains(string path)
    {
        return path.StartsWith(pathPrefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 按相对路径查找资源包，同名文件有多份时取路径以目标相对路径结尾的那一份。
    /// Finds an archive by relative path, preferring the copy whose path ends with that relative path when a name repeats.
    /// </summary>
    internal string FindArchive(string relativeName)
    {
        var name = Path.GetFileName(relativeName);
        if (!archives.TryGetValue(name, out var paths))
            return null;

        var suffix = "/" + relativeName;
        foreach (var path in paths)
        {
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                return path;
        }

        return null;
    }
}