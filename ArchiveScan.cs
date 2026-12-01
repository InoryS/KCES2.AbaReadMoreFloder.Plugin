using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;
using WfSystem.ResourceManagement;

namespace KCES2.AbaReadMoreFloder.Plugin
{
    internal sealed class ArchiveScan
    {
        private readonly ArchiveRoot gameData;
        private readonly ArchiveRoot mod;
        private readonly HashSet<string> originalDirectories;
        private readonly List<string> additionalCatalogPaths = new List<string>();

        internal ArchiveScan(string gameDataRoot, string modRoot, HashSet<string> originalDirectories, ManualLogSource logger)
        {
            this.originalDirectories = originalDirectories;
            gameData = new ArchiveRoot(gameDataRoot, originalDirectories, additionalCatalogPaths, logger);
            if (modRoot != null)
                mod = new ArchiveRoot(modRoot, originalDirectories, additionalCatalogPaths, logger);
        }

        internal IEnumerable<string> AdditionalCatalogPaths => additionalCatalogPaths;

        internal static string NormalizePath(string path)
        {
            return path.Replace('\\', '/').TrimEnd('/');
        }

        internal string ResolveBundlePath(string gameDataPath, string bundleName, string catalogPath)
        {
            if (string.IsNullOrEmpty(catalogPath) || string.IsNullOrEmpty(bundleName) ||
                !bundleName.EndsWith(".aba", StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(bundleName))
                return ResourceLocationMap.GetAssetBundleFileFullPath(gameDataPath, bundleName);

            catalogPath = NormalizePath(catalogPath);
            var ownRoot = gameData.Contains(catalogPath) ? gameData : mod;
            if (ownRoot == null || !ownRoot.Contains(catalogPath))
                return ResourceLocationMap.GetAssetBundleFileFullPath(gameDataPath, bundleName);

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

        private sealed class ArchiveRoot
        {
            private readonly string pathPrefix;
            private readonly Dictionary<string, List<string>> archives = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            internal ArchiveRoot(
                string root, HashSet<string> originalDirectories, List<string> additionalCatalogs, ManualLogSource logger)
            {
                pathPrefix = NormalizePath(root) + "/";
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
                        bool findCatalogs = !originalDirectories.Contains(NormalizePath(directory.FullName));
                        foreach (var entry in directory.EnumerateFileSystemInfos())
                        {
                            if (entry is DirectoryInfo child)
                            {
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

                                paths.Add(NormalizePath(entry.FullName));
                            }
                            else if (findCatalogs && entry.Extension.Equals(".ct", StringComparison.OrdinalIgnoreCase))
                            {
                                catalogs.Add(NormalizePath(entry.FullName));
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

            internal bool Contains(string path)
            {
                return path.StartsWith(pathPrefix, StringComparison.OrdinalIgnoreCase);
            }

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
    }
}
