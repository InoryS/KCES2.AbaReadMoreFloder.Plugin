using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Emit;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using WfSystem.Catalog;
using WfSystem.ResourceManagement;
using WfSystem.ResourceManagement.ResourceProviders;

namespace KCES2.AbaReadMoreFloder.Plugin
{
    internal static class CatalogPatches
    {
        private static readonly HashSet<string> gameDataRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, ArchiveScan> archiveScans =
            new Dictionary<string, ArchiveScan>(StringComparer.OrdinalIgnoreCase);
        private static Func<string, bool> shouldScanMod;
        private static ManualLogSource logger;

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

        private static void RecordLinkedGameDataPaths(IReadOnlyList<string> linkGameDataPaths, bool ___hasStartedInitialization)
        {
            if (___hasStartedInitialization)
                return;

            gameDataRoots.Clear();
            archiveScans.Clear();
            if (linkGameDataPaths == null)
                return;

            // CRC passes its linked KCES2 GameData here. Legacy game archives use a separate parameter.
            foreach (var path in linkGameDataPaths)
            {
                if (!string.IsNullOrWhiteSpace(path))
                    gameDataRoots.Add(ArchiveScan.NormalizePath(path));
            }
        }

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

            string kcesRoot = Path.GetDirectoryName(gameDataRoot);
            bool includeMod = shouldScanMod(kcesRoot);
            var scan = new ArchiveScan(gameDataRoot, includeMod ? Path.Combine(kcesRoot, "MOD") : null, originalDirectories, logger);
            archiveScans[gameDataRoot] = scan;

            var catalogNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var location in __result)
                catalogNames.Add(Path.GetFileName(location.InternalId));

            int added = 0;
            foreach (var path in scan.AdditionalCatalogPaths)
            {
                var name = Path.GetFileName(path);
                if (catalogNames.Contains(name))
                {
                    logger.LogWarning($"Skipping duplicate catalog: {path}");
                    continue;
                }

                // Validate additional catalogs here so a broken catalog cannot fail the game's entire load group.
                var catalog = ReadAdditionalCatalog(path, scan);
                if (catalog == null)
                    continue;

                __result.Add(new ResourceLocationBase(path, path, typeof(CatalogProvider).FullName, typeof(AssetBundleCatalog))
                {
                    Data = catalog
                });
                catalogNames.Add(name);
                added++;
            }

            logger.LogInfo($"Added {added} catalogs from '{gameDataRoot}'. Root MOD scan: {includeMod}.");
        }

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

        private static bool ProvideScannedCatalog(ProvideHandle providerHandle)
        {
            if (providerHandle.Location.Data is AssetBundleCatalog catalog)
            {
                providerHandle.Complete(catalog, true, null);
                return false;
            }

            return true;
        }

        private static IEnumerable<CodeInstruction> LoadArchiveFromScan(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var original = AccessTools.DeclaredMethod(typeof(ResourceLocationMap), nameof(ResourceLocationMap.GetAssetBundleFileFullPath));
            var replacement = AccessTools.DeclaredMethod(typeof(CatalogPatches), nameof(ResolveBundlePath));
            int callIndex = code.FindIndex(instruction => instruction.Calls(original));
            if (callIndex < 0 || code.FindLastIndex(instruction => instruction.Calls(original)) != callIndex)
                throw new InvalidOperationException("The KCES2 archive resolver call could not be located.");

            // The stock call receives the GameData path and archive name. Pass its catalog too.
            var call = code[callIndex];
            call.opcode = OpCodes.Ldarg_0;
            call.operand = null;
            code.Insert(callIndex + 1, new CodeInstruction(OpCodes.Call, replacement));
            return code;
        }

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
}
