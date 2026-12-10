using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using BepInEx.Logging;
using HarmonyLib;
using KCES2.AbaReadMoreFloder.Plugin.HotReload;
using KCES2.AbaReadMoreFloder.Plugin.Scanning;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using WfSystem.Catalog;
using WfSystem.ResourceManagement;
using WfSystem.ResourceManagement.ResourceProviders;

namespace KCES2.AbaReadMoreFloder.Plugin.Hooks;

/// <summary>
/// 替换游戏的目录表加载流程：把子目录中的 .ct 追加进加载列表，并把资源包查找重定向到扫描到的 .aba。
/// Replaces the game's catalog loading flow: appends .ct files found in subfolders and redirects archive lookups to the scanned .aba files.
/// </summary>
internal static class CatalogPatches
{
    /// <summary>
    /// 本次启动被视为游戏数据根目录的路径集合。KCES2 只有一个，CRC3D3 由链接目录填充。
    /// The paths treated as GameData roots for this launch; KCES2 has one, CRC3D3 fills them from linked directories.
    /// </summary>
    private static readonly HashSet<string> gameDataRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 按 GameData 根目录缓存的扫描结果，供资源包查找复用，避免每次查找都重新遍历磁盘。
    /// Scan results cached per GameData root so archive lookups reuse them instead of walking the disk every time.
    /// </summary>
    private static readonly Dictionary<string, ArchiveScan> archiveScans =
        new Dictionary<string, ArchiveScan>(StringComparer.OrdinalIgnoreCase);

    private static Func<string, bool> shouldScanMod;
    private static ManualLogSource logger;

    /// <summary>
    /// 安装全部补丁。scanLinkedGameData 为 true 时从 AssetManager 初始化参数取 GameData 路径，否则直接用 gameRoot/GameData。
    /// Installs all patches. When scanLinkedGameData is true the GameData paths come from AssetManager's initialization arguments, otherwise gameRoot/GameData is used directly.
    /// </summary>
    internal static void Apply(Harmony harmony, string gameRoot, Func<string, bool> scanModFolder,
        ManualLogSource log, bool scanLinkedGameData)
    {
        gameDataRoots.Clear();
        archiveScans.Clear();
        shouldScanMod = scanModFolder;
        logger = log;

        if (scanLinkedGameData)
        {
            harmony.Patch(
                AccessTools.DeclaredMethod(typeof(AssetManager), nameof(AssetManager.InitializeAsync)),
                prefix: new HarmonyMethod(typeof(CatalogPatches), nameof(RecordLinkedGameDataPaths)));
        }
        else
        {
            gameDataRoots.Add(ArchiveScan.NormalizePath(Path.Combine(gameRoot, "GameData")));
        }

        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(ResourceLocationMap), nameof(ResourceLocationMap.CreateAssetBundleResource)),
            transpiler: new HarmonyMethod(typeof(CatalogPatches), nameof(LoadArchiveFromScan)));
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(CatalogProvider), nameof(CatalogProvider.Provide)),
            prefix: new HarmonyMethod(typeof(CatalogPatches), nameof(ProvideScannedCatalog)));
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(InitializationOperation), "SearchCatalogFiles"),
            postfix: new HarmonyMethod(typeof(CatalogPatches), nameof(AddScannedCatalogs)));
    }

    /// <summary>
    /// 记录 CRC3D3 传入的链接目录。重复初始化时以最新一次为准，所以先清空旧结果。
    /// Records the linked directories passed by CRC3D3, clearing stale results first because a re-initialization provides the authoritative list.
    /// </summary>
    private static void RecordLinkedGameDataPaths(IReadOnlyList<string> linkGameDataPaths, bool ___hasStartedInitialization)
    {
        if (___hasStartedInitialization)
            return;

        gameDataRoots.Clear();
        archiveScans.Clear();
        if (linkGameDataPaths == null)
            return;

        // CRC3D3 通过这个参数传入它链接的 KCES2 GameData；旧版游戏的资源包走另一套参数。
        // CRC3D3 passes its linked KCES2 GameData here; legacy game archives use a separate parameter.
        foreach (var path in linkGameDataPaths)
        {
            if (!string.IsNullOrWhiteSpace(path))
                gameDataRoots.Add(ArchiveScan.NormalizePath(path));
        }
    }

    /// <summary>
    /// 在游戏扫描完原有目录表后，追加子目录里发现的目录表。逐个校验，避免一个坏文件拖垮整组加载。
    /// Appends the catalogs found in subfolders after the game finishes its own scan, validating each one so a single corrupt file cannot break the whole load group.
    /// </summary>
    private static void AddScannedCatalogs(
        InitializationOperation __instance, IReadOnlyList<string> ___catalogDirectorys, List<IResourceLocation> __result)
    {
        if (__instance.localMode || ___catalogDirectorys == null)
            return;

        var originalDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string gameDataRoot = null;
        foreach (var directory in ___catalogDirectorys)
        {
            if (!string.IsNullOrEmpty(directory))
            {
                var normalized = ArchiveScan.NormalizePath(directory);
                originalDirectories.Add(normalized);
                if (gameDataRoots.Contains(normalized))
                    gameDataRoot = normalized;
            }
        }

        if (gameDataRoot == null)
            return;

        // MOD 目录与 CR EditSystem.exe 同级，即 GameData 的上一级目录下的 MOD。
        // The MOD folder sits next to CR EditSystem.exe, that is, under the parent of GameData.
        string kcesRoot = Path.GetDirectoryName(gameDataRoot);
        bool includeMod = shouldScanMod(kcesRoot);
        var scan = new ArchiveScan(gameDataRoot, includeMod ? Path.Combine(kcesRoot, "MOD") : null, originalDirectories, logger);
        archiveScans[gameDataRoot] = scan;

        // 同名 .ct 只留一份，优先级从低到高依次是：游戏自带、GameData 子文件夹、MOD。
        // Only one catalog per file name survives, with the priority rising from the game's own files to GameData subfolders to MOD.
        var winners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in OrderByPriority(scan))
        {
            var name = Path.GetFileName(path);
            if (winners.TryGetValue(name, out var previous))
                logger.LogInfo($"Catalog '{name}' is overridden by '{path}' (was '{previous}').");
            winners[name] = path;
        }

        // 游戏自带目录表的位置，用于被更高优先级版本就地替换。
        // Positions of the game's own catalogs, replaced in place by the higher-priority version.
        var originalIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < __result.Count; i++)
            originalIndex[Path.GetFileName(__result[i].InternalId)] = i;

        int added = 0;
        int replaced = 0;
        var replacements = new Dictionary<int, IResourceLocation>();
        var appended = new List<IResourceLocation>();
        var tracked = new List<KeyValuePair<string, AssetBundleCatalog>>();

        foreach (var pair in winners)
        {
            // 在这里就把目录表读通，坏目录表只会被跳过，不会让游戏整组加载失败。
            // Validate each catalog here so a broken one is merely skipped instead of failing the game's entire load group.
            var catalog = ReadAdditionalCatalog(pair.Value, scan);
            if (catalog == null)
                continue;

            var location = new ResourceLocationBase(pair.Value, pair.Value, typeof(CatalogProvider).FullName, typeof(AssetBundleCatalog))
            {
                Data = catalog
            };

            if (originalIndex.TryGetValue(pair.Key, out var index))
            {
                // 就地替换：游戏自带的那份同名目录表不再加载，由这里提供的一份取代。
                // Replace in place: the game's own catalog with this name is no longer loaded and the one supplied here takes its place.
                replacements[index] = location;
                replaced++;
            }
            else
            {
                appended.Add(location);
                added++;
            }

            tracked.Add(new KeyValuePair<string, AssetBundleCatalog>(pair.Value, catalog));
        }

        foreach (var pair in replacements)
            __result[pair.Key] = pair.Value;
        __result.AddRange(appended);

        // 记录基线，热重载据此判断这些目录表是否还在、内容是否被换过。
        // Record the baseline so hot reload can tell whether these catalogs still exist and whether their content was replaced.
        foreach (var pair in tracked)
            HotReloadManager.TrackAdded(pair.Key, pair.Value);

        logger.LogInfo($"Added {added} and overrode {replaced} catalogs from '{gameDataRoot}'. Root MOD scan: {includeMod}.");

        // 扫描结果已经写进补丁缓存，登记作用域后热重载才能用同样的参数重建。
        // The scan results are cached in the patches, so registering the scope lets hot reload rebuild with identical arguments.
        HotReloadManager.RegisterScope(gameDataRoot, includeMod ? Path.Combine(kcesRoot, "MOD") : null, originalDirectories);
    }

    /// <summary>
    /// 按优先级从低到高排列扫描到的目录表：GameData 子文件夹在前，MOD 在后。
    /// Orders the scanned catalogs from the lowest to the highest priority, with GameData subfolders first and MOD last.
    /// </summary>
    internal static IEnumerable<string> OrderByPriority(ArchiveScan scan)
    {
        return scan.AdditionalCatalogPaths.OrderBy(path => scan.IsFromMod(path) ? 1 : 0);
    }

    /// <summary>
    /// 读取并校验一个新增目录表：结构完整、资源下标不越界、引用的资源包都能找到。
    /// Reads and validates an additional catalog: well-formed structure, in-range resource indexes, and every referenced archive resolvable.
    /// </summary>
    private static AssetBundleCatalog ReadAdditionalCatalog(string path, ArchiveScan scan)
    {
        try
        {
            var catalog = CatalogUtility.FromCatalog<AssetBundleCatalog>(path);
            if (catalog == null || catalog.resourceFileNames == null || catalog.resourceFileNames.Length == 0 ||
                catalog.items == null || Array.Exists(catalog.items,
                    item => item == null || item.resourceIndex < 0 || item.resourceIndex >= catalog.resourceFileNames.Length))
            {
                logger.LogWarning($"Skipping invalid asset catalog: {path}");
                return null;
            }

            ResourceLocationMap.TryGetGameDataPathFromCatalogFilePath(path, out var gameDataPath);
            foreach (var name in catalog.resourceFileNames)
            {
                var archivePath = scan.ResolveBundlePath(gameDataPath, name, path)
                    ?? ResourceLocationMap.GetAssetBundleFileFullPath(gameDataPath, name);
                if (string.IsNullOrEmpty(archivePath))
                {
                    logger.LogWarning($"Skipping catalog with missing archive '{name}': {path}");
                    return null;
                }
            }

            return catalog;
        }
        catch (Exception ex)
        {
            logger.LogWarning($"Could not read catalog '{path}': {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 新增目录表已经带着解析好的内容，直接完成请求，跳过游戏自己的读取。
    /// A scanned catalog already carries its parsed content, so complete the request and skip the game's own loading.
    /// </summary>
    private static bool ProvideScannedCatalog(ProvideHandle providerHandle)
    {
        if (providerHandle.Location.Data is AssetBundleCatalog catalog)
        {
            providerHandle.Complete(catalog, true, null);
            return false;
        }

        return true;
    }

    /// <summary>
    /// 用热重载重新扫描的结果替换解析器缓存，让新目录表引用的资源包能被定位到。
    /// Replaces the resolver cache with hot reload's fresh scan results so archives referenced by new catalogs can be located.
    /// </summary>
    internal static void ReplaceScans(Dictionary<string, ArchiveScan> scans)
    {
        archiveScans.Clear();
        foreach (var pair in scans)
            archiveScans[pair.Key] = pair.Value;
    }

    /// <summary>
    /// 让游戏的资源包解析调用额外带上目录表路径，从而能把新目录表引用的资源包定位到扫描结果里。
    /// Feeds the catalog path into the game's archive resolver so archives referenced by a scanned catalog can be located in the scan results.
    /// </summary>
    private static IEnumerable<CodeInstruction> LoadArchiveFromScan(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        var original = AccessTools.DeclaredMethod(typeof(ResourceLocationMap), nameof(ResourceLocationMap.GetAssetBundleFileFullPath));
        var replacement = AccessTools.DeclaredMethod(typeof(CatalogPatches), nameof(ResolveBundlePath));
        int callIndex = code.FindIndex(instruction => instruction.Calls(original));
        if (callIndex < 0 || code.FindLastIndex(instruction => instruction.Calls(original)) != callIndex)
            throw new InvalidOperationException("The KCES2 archive resolver call could not be located.");

        // 原有调用只有 GameData 路径和资源包名，这里把栈上的 this（目录表）也传下去。
        // The stock call only receives the GameData path and the archive name, so push this (the catalog) as well.
        var call = code[callIndex];
        call.opcode = OpCodes.Ldarg_0;
        call.operand = null;
        code.Insert(callIndex + 1, new CodeInstruction(OpCodes.Call, replacement));
        return code;
    }

    /// <summary>
    /// 依次用每个扫描结果解析资源包，都不认领时回退到游戏原有查找。
    /// Asks every scan result to resolve the archive and falls back to the game's own lookup when none claims it.
    /// </summary>
    private static string ResolveBundlePath(string gameDataPath, string bundleName, IAssetCatalog catalog)
    {
        foreach (var scan in archiveScans.Values)
        {
            var path = scan.ResolveBundlePath(gameDataPath, bundleName, catalog.catalogFilePath);
            if (path != null)
                return path;
        }

        return ResourceLocationMap.GetAssetBundleFileFullPath(gameDataPath, bundleName);
    }
}