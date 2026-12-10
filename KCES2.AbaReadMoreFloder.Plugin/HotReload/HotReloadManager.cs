using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;
using KCES2.AbaReadMoreFloder.Plugin.Hooks;
using KCES2.AbaReadMoreFloder.Plugin.Scanning;
using UnityEngine.ResourceManagement.ResourceLocations;
using WfSystem.Catalog;
using WfSystem.ResourceManagement;

namespace KCES2.AbaReadMoreFloder.Plugin.HotReload;

/// <summary>
/// 在游戏运行中重新扫描资源目录，并把目录表的新增、删除、替换同步到游戏的 ResourceLocationMap。
/// Rescans the asset trees at runtime and syncs catalog additions, removals and replacements into the game's ResourceLocationMap.
/// </summary>
internal static class HotReloadManager
{
    /// <summary>
    /// 一个扫描作用域，记住初次加载时的根目录、"游戏原有目录"以及该安装的自动监视设置。
    /// One scan scope, remembering the roots and the game's own directories from the initial load plus that installation's auto-watch settings.
    /// </summary>
    private sealed class Scope
    {
        internal string GameDataRoot;
        internal string ModRoot;
        internal HashSet<string> OriginalDirectories;
        internal bool AutoWatch;
        internal double DebounceSeconds;
    }

    /// <summary>
    /// 由本插件加入游戏的一张目录表，连同它加入时的文件指纹，用来判断内容是否被替换。
    /// One catalog this plugin added to the game, with the file stamp taken when added, used to detect replacement.
    /// </summary>
    private sealed class ManagedCatalog
    {
        internal AssetBundleCatalog Catalog;
        internal long WriteTicks;
        internal long Length;

        /// <summary>
        /// 该目录表引用的 .aba 路径及其指纹。资源包内容被替换时 .ct 本身不变，只能靠这份记录发现。
        /// The .aba paths this catalog references with their stamps. Replacing a bundle leaves the .ct untouched, so only this record can notice it.
        /// </summary>
        internal string[] BundlePaths = Array.Empty<string>();
        internal long[] BundleWriteTicks = Array.Empty<long>();
        internal long[] BundleLengths = Array.Empty<long>();
    }

    /// <summary>
    /// 运行时被证明有问题的目录表，记录指纹以免每轮重扫都重试同一次崩溃；文件变化后指纹不符会自动重试。
    /// Catalogs proven broken at runtime, stamped so the same crash is not retried on every rescan; a changed file no longer matches and is retried.
    /// </summary>
    private sealed class FailedCatalog
    {
        internal long WriteTicks;
        internal long Length;
        internal string Reason;
    }

    private static readonly Dictionary<string, ManagedCatalog> managed = new Dictionary<string, ManagedCatalog>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, FailedCatalog> failed = new Dictionary<string, FailedCatalog>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Scope> scopes = new Dictionary<string, Scope>(StringComparer.OrdinalIgnoreCase);
    private static readonly List<string> rootOrder = new List<string>();

    private static ArchiveWatcher watcher;
    private static ManualLogSource logger;
    private static Func<string, bool> getAutoWatch;
    private static Func<string, double> getDebounceSeconds;

    /// <summary>
    /// 保存配置读取委托。CRC3D3 要到扫描时才知道所链接的安装目录，因此设置项在登记作用域时才真正解析。
    /// Stores the config accessors. CRC3D3 only learns its linked installation during the scan, so settings are resolved when a scope is registered.
    /// </summary>
    internal static void Apply(Func<string, bool> autoWatchAccessor, Func<string, double> debounceAccessor, ManualLogSource log)
    {
        logger = log;
        getAutoWatch = autoWatchAccessor;
        getDebounceSeconds = debounceAccessor;
        Reset();
    }

    /// <summary>
    /// 登记一次启动扫描所用的作用域。只有开启自动监视时才建立文件监视器，手动重载不依赖它。
    /// Registers the scope used by an initial scan. File watchers are only created when auto watch is on; manual reload does not need them.
    /// </summary>
    internal static void RegisterScope(string gameDataRoot, string modRoot, HashSet<string> originalDirectories)
    {
        if (string.IsNullOrEmpty(gameDataRoot))
            return;

        // 安装根目录就是 GameData 的上一级，KCES2 与 CRC3D3 的配置查找规则因此一致。
        // The installation root is GameData's parent, so config lookup works the same for KCES2 and CRC3D3.
        var kcesRoot = Path.GetDirectoryName(gameDataRoot) ?? gameDataRoot;
        bool autoWatch;
        double debounce;
        try
        {
            // 两个设置都在这里解析一次并缓存，避免每帧读配置。
            // Both settings are resolved once here and cached so no frame reads the config.
            autoWatch = getAutoWatch != null && getAutoWatch(kcesRoot);
            debounce = getDebounceSeconds == null ? 10 : getDebounceSeconds(kcesRoot);
        }
        catch (Exception ex)
        {
            logger.LogWarning($"Could not read the hot reload settings: {ex.Message}");
            return;
        }

        var scope = new Scope
        {
            GameDataRoot = gameDataRoot,
            ModRoot = modRoot,
            OriginalDirectories = originalDirectories,
            AutoWatch = autoWatch,
            DebounceSeconds = debounce < 0.1 ? 0.1 : debounce
        };

        if (!scopes.ContainsKey(gameDataRoot))
            rootOrder.Add(gameDataRoot);
        scopes[gameDataRoot] = scope;

        // 作用域与它自己的设置各打一行，实机排查时能直接看出 CRC3D3 读的是哪个安装的配置。
        // One line per scope with its own settings, so a real run shows which installation CRC3D3 read its config from.
        logger.LogInfo($"Hot reload scope '{gameDataRoot}': AutoWatch={scope.AutoWatch}, " +
            $"debounce={scope.DebounceSeconds:0.##}s, MOD='{modRoot ?? "<none>"}'.");

        // 即使所有作用域都关掉自动监视，也要同步一次以移除遗留的监视器。
        // Sync even when every scope has auto watch off, so a stale watcher is removed.
        SyncWatchers();
    }

    /// <summary>
    /// 让文件监视器的目录集合与开启自动监视的作用域保持一致。
    /// Aligns the watcher's directory set with the scopes that have auto watch enabled.
    /// </summary>
    private static void SyncWatchers()
    {
        var all = new List<string>();
        foreach (var entry in scopes.Values)
        {
            if (!entry.AutoWatch)
                continue;

            all.Add(entry.GameDataRoot);
            if (!string.IsNullOrEmpty(entry.ModRoot))
                all.Add(entry.ModRoot);
        }

        if (all.Count == 0)
        {
            // 没有目录需要监视时释放监视器，避免留下无用的文件句柄。
            // Release the watcher when nothing needs watching so no file handles are left open.
            watcher?.Dispose();
            watcher = null;
            return;
        }

        if (watcher == null)
            watcher = new ArchiveWatcher(logger);

        // 增量同步，多次扫描不会重复创建监视器，也不会丢掉先前作用域的目录。
        // Sync incrementally so repeated scans never duplicate watchers or drop earlier scopes.
        watcher.Sync(all);
    }

    /// <summary>
    /// 记录一张已经通过常规流程加入游戏的目录表，作为后续 diff 的基线。
    /// Records a catalog the normal flow already added to the game, as the baseline for later diffs.
    /// </summary>
    internal static void TrackAdded(string catalogPath, AssetBundleCatalog catalog)
    {
        if (string.IsNullOrEmpty(catalogPath) || catalog == null)
            return;

        var key = ArchiveScan.NormalizePath(catalogPath);
        TrackBaseline(key, catalog);
    }

    /// <summary>
    /// 每帧检查自动监视。只有开启自动监视的作用域才会在文件变化后重建。
    /// Checks auto watch every frame; only scopes with auto watch on rebuild after file changes.
    /// </summary>
    internal static void Tick()
    {
        if (scopes.Count == 0 || watcher == null)
            return;

        double debounce = double.MaxValue;
        foreach (var scope in scopes.Values)
        {
            if (!scope.AutoWatch)
                continue;

            if (scope.DebounceSeconds < debounce)
                debounce = scope.DebounceSeconds;
        }

        // 没有作用域开启自动监视时 debounce 仍是初始值，此时不应消费任何事件。
        // With no scope watching, debounce is still the initial value and no event may be consumed.
        if (debounce == double.MaxValue)
            return;

        try
        {
            if (watcher.ConsumeDirty(debounce))
                Rebuild("auto watch");
        }
        catch (Exception ex)
        {
            // 热重载失败不应该影响游戏本身，记录后等待下一次变化。
            // A failed hot reload must never harm the game; log it and wait for the next change.
            logger.LogError($"Hot reload failed: {ex}");
        }
    }

    /// <summary>
    /// 立即重新扫描并应用改动，供快捷键调用。与自动监视完全独立，自动监视关闭时也能用。
    /// Rescans and applies changes immediately, called by the shortcut. Fully independent of auto watch and usable when it is off.
    /// </summary>
    internal static void ReloadNow()
    {
        if (scopes.Count == 0)
        {
            logger.LogWarning("Nothing to reload yet: the game has not scanned its catalogs.");
            return;
        }

        try
        {
            Rebuild("manual reload");
        }
        catch (Exception ex)
        {
            logger.LogError($"Manual reload failed: {ex}");
        }
    }

    /// <summary>
    /// 重新扫描全部作用域，按路径比对后批量移除与添加，让游戏的回调只触发两轮重建。
    /// Rescans every scope, diffs by path, then removes and adds in two batches so the game's callbacks fire only twice.
    /// </summary>
    private static void Rebuild(string trigger)
    {
        var locationMap = GameResource.AssetManager == null ? null : GameResource.AssetManager.locationMap;
        if (locationMap == null)
        {
            logger.LogWarning($"Hot reload skipped ({trigger}): the game's resource map is not ready.");
            return;
        }

        logger.LogInfo($"Hot reload started ({trigger}).");

        var freshScans = new Dictionary<string, ArchiveScan>(StringComparer.OrdinalIgnoreCase);
        var desired = new List<string>();
        foreach (var root in rootOrder)
        {
            // 每个登记过的作用域都重扫一次，手动重载与自动监视共用这条路径。
            // Every registered scope is rescanned; manual reload and auto watch share this path.
            var scope = scopes[root];

            var scan = new ArchiveScan(scope.GameDataRoot, scope.ModRoot, scope.OriginalDirectories, logger);
            freshScans[root] = scan;

            // 与启动时用同一套优先级归并，否则 GameData 子文件夹里的同名 .ct 会被当成新增再加一遍。
            // Merge with the same priority rules as startup, otherwise a same-named .ct in a GameData subfolder is added a second time.
            var winners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in CatalogPatches.OrderByPriority(scan))
                winners[Path.GetFileName(path)] = path;
            desired.AddRange(winners.Values);
        }

        // 先换掉解析器用的扫描结果，新目录表引用的 .aba 才能被正确定位。
        // Swap the resolver's scan results first so archives referenced by new catalogs resolve correctly.
        CatalogPatches.ReplaceScans(freshScans);

        var desiredSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in desired)
            desiredSet.Add(path);

        var toRemove = new List<AssetBundleCatalog>();
        var removeKeys = new List<string>();
        var toUnload = new List<AssetBundleCatalog>();
        foreach (var pair in managed)
        {
            // 文件消失或被替换都要先移除，替换场景随后会重新加入新版本。
            // A vanished or replaced file is removed first; a replacement is re-added right afterwards.
            if (desiredSet.Contains(pair.Key) && !HasChanged(pair.Key, pair.Value))
                continue;

            toRemove.Add(pair.Value.Catalog);
            removeKeys.Add(pair.Key);

            // 只有资源包内容变了才需要卸载；单纯换 .ct 时旧 bundle 仍然有效，可以直接复用。
            // Only a changed archive needs unloading; a new .ct alone leaves the old bundle valid and reusable.
            if (BundlesChanged(pair.Value))
                toUnload.Add(pair.Value.Catalog);
        }

        if (toRemove.Count > 0)
        {
            // 先让游戏忘掉这些目录表，再卸载 bundle，避免部件管理器在卸载后仍去取资源。
            // Let the game forget these catalogs before unloading, so no parts manager fetches an asset from an unloaded bundle.
            locationMap.Remove(toRemove);
            foreach (var key in removeKeys)
                managed.Remove(key);
            logger.LogInfo($"Hot reload removed {toRemove.Count} catalogs.");

            foreach (var catalog in toUnload)
                AssetBundleReload.Unload(catalog, logger);
            if (toUnload.Count > 0)
                logger.LogInfo($"Hot reload unloaded {toUnload.Count} bundles so their new content is read from disk.");
        }

        var toAdd = new List<IAssetCatalog>();
        var addedPaths = new List<string>();
        int skipped = 0;
        foreach (var path in desired)
        {
            if (managed.ContainsKey(path))
                continue;

            // 同一份坏文件不重复尝试，否则每轮重扫都会再崩一次；改过文件后指纹变化即可重试。
            // Never retry the same broken file, or every rescan crashes again; editing the file changes its stamp and re-enables the retry.
            if (failed.TryGetValue(path, out var previous) && !HasChanged(path, previous))
                continue;

            var catalog = LoadCatalogForHotReload(path, out var skipReason);
            if (catalog == null)
            {
                skipped++;
                if (skipReason != null)
                    logger.LogWarning($"Hot reload skipped '{path}': {skipReason}");
                continue;
            }

            toAdd.Add(catalog);
            addedPaths.Add(path);
        }

        if (toAdd.Count > 0)
        {
            // 运行中无法移除游戏自带的那份同名目录表，此时两份会同时存在，优先级要等重启才可靠。
            // The game's own same-named catalog cannot be removed at runtime, so both coexist and the priority only becomes reliable after a restart.
            foreach (var path in addedPaths)
            {
                if (ConflictsWithGameCatalog(locationMap, path))
                    logger.LogWarning($"'{Path.GetFileName(path)}' also exists in the game's own folders; " +
                        "the MOD copy only takes priority after a restart.");
            }

            AddCatalogs(locationMap, toAdd, addedPaths);
        }

        if (toRemove.Count == 0 && toAdd.Count == 0)
            logger.LogInfo($"Hot reload finished ({trigger}): no catalog changes ({skipped} skipped).");
    }

    /// <summary>
    /// 把一批目录表加入游戏。中途抛异常时逐个隔离：成功的登记基线，失败的回滚登记并加入黑名单，避免反复崩溃。
    /// Adds a batch of catalogs. If it throws, isolates each one: successes keep their baseline while failures are rolled back and blacklisted so the crash never repeats.
    /// </summary>
    private static void AddCatalogs(ResourceLocationMap locationMap, List<IAssetCatalog> toAdd, List<string> paths)
    {
        try
        {
            locationMap.Add(toAdd);
            logger.LogInfo($"Hot reload added {toAdd.Count} catalogs.");
            for (int i = 0; i < toAdd.Count; i++)
                TrackBaseline(paths[i], (AssetBundleCatalog)toAdd[i]);
            return;
        }
        catch (Exception ex)
        {
            // 游戏的 Add 会同步回调部件管理器，坏资源就是在那个回调里抛出来的。
            // The game's Add synchronously invokes the parts managers, and a broken asset throws from inside that callback.
            logger.LogWarning($"Hot reload could not add {toAdd.Count} catalogs together, isolating them: {ex.Message}");
        }

        foreach (var pair in new List<KeyValuePair<string, IAssetCatalog>>(Zip(paths, toAdd)))
        {
            var path = pair.Key;
            var catalog = (AssetBundleCatalog)pair.Value;
            try
            {
                locationMap.Add(new IAssetCatalog[] { catalog });
                TrackBaseline(path, catalog);
                logger.LogInfo($"Hot reload added '{path}'.");
            }
            catch (Exception ex)
            {
                failed[path] = new FailedCatalog
                {
                    WriteTicks = ReadWriteTicks(path),
                    Length = ReadLength(path),
                    Reason = ex.Message
                };
                logger.LogError($"Hot reload rolled back '{path}' after a runtime failure: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// 把路径与目录表配对，便于在隔离循环里同时拿到两者。
    /// Pairs paths with catalogs so the isolation loop can iterate over both.
    /// </summary>
    private static IEnumerable<KeyValuePair<string, IAssetCatalog>> Zip(List<string> paths, List<IAssetCatalog> catalogs)
    {
        for (int i = 0; i < paths.Count && i < catalogs.Count; i++)
            yield return new KeyValuePair<string, IAssetCatalog>(paths[i], catalogs[i]);
    }

    /// <summary>
    /// 记录一张已成功加入的目录表及其文件指纹，并清除它可能残留的失败记录。
    /// Records a successfully added catalog with its file stamp and clears any leftover failure entry.
    /// </summary>
    private static void TrackBaseline(string path, AssetBundleCatalog catalog)
    {
        failed.Remove(path);
        var entry = new ManagedCatalog
        {
            Catalog = catalog,
            WriteTicks = ReadWriteTicks(path),
            Length = ReadLength(path)
        };

        // 同时记录它引用的资源包，这样只替换 .aba 也能被发现。
        // Also record the archives it references, so replacing only a .aba is still detected.
        var bundles = catalog.assetBundleResourcePacks;
        if (bundles != null && bundles.Length > 0)
        {
            entry.BundlePaths = new string[bundles.Length];
            entry.BundleWriteTicks = new long[bundles.Length];
            entry.BundleLengths = new long[bundles.Length];
            for (int i = 0; i < bundles.Length; i++)
            {
                var bundlePath = bundles[i] == null || bundles[i].location == null ? string.Empty : bundles[i].location.InternalId;
                entry.BundlePaths[i] = bundlePath;
                entry.BundleWriteTicks[i] = ReadWriteTicks(bundlePath);
                entry.BundleLengths[i] = ReadLength(bundlePath);
            }
        }

        managed[path] = entry;
    }

    /// <summary>
    /// 判断某个待添加的目录表是否与游戏自带的同名目录表冲突。冲突时运行中无法让 MOD 版本胜出。
    /// Whether a catalog about to be added clashes with a same-named one the game loaded itself. On a clash the MOD copy cannot win at runtime.
    /// </summary>
    private static bool ConflictsWithGameCatalog(ResourceLocationMap locationMap, string path)
    {
        var name = Path.GetFileName(path);
        foreach (var catalog in locationMap.catalogs)
        {
            var catalogPath = (catalog as ICatalog)?.catalogFilePath;
            if (string.IsNullOrEmpty(catalogPath))
                continue;

            if (!string.Equals(Path.GetFileName(catalogPath), name, StringComparison.OrdinalIgnoreCase))
                continue;

            // 已经由本插件管理的那份不算冲突，它会在本轮被正常替换。
            // A copy this plugin already manages is not a clash; it is replaced normally in this round.
            if (managed.ContainsKey(ArchiveScan.NormalizePath(catalogPath)))
                continue;

            return true;
        }

        return false;
    }

    /// <summary>
    /// 读取一张目录表并补齐游戏加载所需的字段。无法安全加载时返回 null 并给出原因。
    /// Reads one catalog and fills in the fields the game needs to load it. Returns null with a reason when it cannot be loaded safely.
    /// </summary>
    private static AssetBundleCatalog LoadCatalogForHotReload(string path, out string skipReason)
    {
        skipReason = null;
        try
        {
            var catalog = CatalogUtility.FromCatalog<AssetBundleCatalog>(path);
            if (catalog == null || catalog.resourceFileNames == null || catalog.resourceFileNames.Length == 0 ||
                catalog.items == null || Array.Exists(catalog.items,
                    item => item == null || item.resourceIndex < 0 || item.resourceIndex >= catalog.resourceFileNames.Length))
            {
                skipReason = "invalid catalog structure";
                return null;
            }

            // 加密目录表只有在初始化阶段才能解密，热添加会加载出坏资源，只能等重启。
            // An encrypted catalog can only be decrypted during initialization, so a hot add would load broken assets and must wait for a restart.
            if (catalog.isEncrypted)
            {
                skipReason = "encrypted catalogs need a restart";
                return null;
            }

            // 游戏只在初始化阶段填充这个数组，热添加必须自己补上，否则首次取资源会空引用。
            // The game only fills this array during initialization, so a hot add must fill it or the first asset lookup throws.
            catalog.assetBundleResourcePacks = ResourceLocationMap.CreateAssetBundleResource(catalog).ToArray();
            if (catalog.assetBundleResourcePacks.Length == 0)
            {
                skipReason = "no asset bundle could be resolved";
                return null;
            }

            // 反序列化不会恢复 item 到 catalog 的反向引用，缺失时 GetLocation 会空引用。
            // Deserialization does not restore the item-to-catalog back reference, and GetLocation throws without it.
            foreach (var item in catalog.items)
                item.catalog = catalog;

            return catalog;
        }
        catch (Exception ex)
        {
            skipReason = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// 判断已登记的目录表是否被替换过：.ct 本身变了，或它引用的任一 .aba 变了。
    /// Whether a tracked catalog was replaced: either the .ct changed or any .aba it references changed.
    /// </summary>
    private static bool HasChanged(string path, ManagedCatalog entry)
    {
        if (ReadWriteTicks(path) != entry.WriteTicks || ReadLength(path) != entry.Length)
            return true;

        for (int i = 0; i < entry.BundlePaths.Length; i++)
        {
            var bundlePath = entry.BundlePaths[i];
            if (string.IsNullOrEmpty(bundlePath))
                continue;

            if (ReadWriteTicks(bundlePath) != entry.BundleWriteTicks[i] ||
                ReadLength(bundlePath) != entry.BundleLengths[i])
                return true;
        }

        return false;
    }

    /// <summary>
    /// 判断是否有资源包内容被替换。为真时必须在移除目录表后卸载对应 bundle，否则缓存仍指向旧文件。
    /// Whether any referenced archive content was replaced. When true the bundle must be unloaded after removal, or the cache keeps pointing at the old file.
    /// </summary>
    private static bool BundlesChanged(ManagedCatalog entry)
    {
        for (int i = 0; i < entry.BundlePaths.Length; i++)
        {
            var bundlePath = entry.BundlePaths[i];
            if (string.IsNullOrEmpty(bundlePath))
                continue;

            if (ReadWriteTicks(bundlePath) != entry.BundleWriteTicks[i] ||
                ReadLength(bundlePath) != entry.BundleLengths[i])
                return true;
        }

        return false;
    }

    /// <summary>
    /// 判断已被判定失败的目录表是否被修改过，改过才值得重试。
    /// Whether a catalog previously deemed broken has been modified, which is the only case worth retrying.
    /// </summary>
    private static bool HasChanged(string path, FailedCatalog entry)
    {
        return ReadWriteTicks(path) != entry.WriteTicks || ReadLength(path) != entry.Length;
    }

    /// <summary>
    /// 读取文件最后写入时间，失败时返回一个让指纹比较必然不相等的最小值。
    /// Reads the file's last write time, returning a minimum value on failure so the stamp comparison always differs.
    /// </summary>
    private static long ReadWriteTicks(string path)
    {
        try
        {
            return File.GetLastWriteTimeUtc(path).Ticks;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
        {
            return long.MinValue;
        }
    }

    /// <summary>
    /// 读取文件长度，失败时返回 -1，与任何真实长度都不相等。
    /// Reads the file length, returning -1 on failure so it never equals a real length.
    /// </summary>
    private static long ReadLength(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
        {
            return -1;
        }
    }

    /// <summary>
    /// 清空全部状态并停止监视。
    /// Clears all state and stops watching.
    /// </summary>
    private static void Reset()
    {
        watcher?.Dispose();
        watcher = null;
        managed.Clear();
        failed.Clear();
        scopes.Clear();
        rootOrder.Clear();
    }

    /// <summary>
    /// 停止监视并释放资源。游戏关闭时调用。
    /// Stops watching and releases resources, called when the game shuts down.
    /// </summary>
    internal static void Shutdown()
    {
        Reset();
    }
}