using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace KCES2.AbaReadMoreFloder.Plugin
{
    [BepInPlugin(PluginId, "KCES2 Aba Read More Folders", "1.1.1")]
    [BepInProcess("CR EditSystem.exe")]
    [BepInProcess("CRC 3D 3.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private const string PluginId = "Github.MeidoPromotionAssociation.KCES2.AbaReadMoreFloder.Plugin";
        private const string LegacyPluginId = "com.meidopromotionassociation.kces2.abareadmorefolder";

        private void Awake()
        {
            bool isCrc = string.Equals(Paths.ProcessName, "CRC 3D 3", StringComparison.OrdinalIgnoreCase);
            var harmony = new Harmony(PluginId);
            try
            {
                Func<string, bool> shouldScanMod;
                if (isCrc)
                {
                    shouldScanMod = kcesRoot => ReadScanModSetting(Path.Combine(kcesRoot, "BepInEx", "config"), Logger);
                }
                else
                {
                    bool defaultScanMod = File.Exists(Config.ConfigFilePath) || ReadScanModSetting(Paths.ConfigPath, Logger);
                    var scanMod = Config.Bind("Scan", "ScanModFolder", defaultScanMod,
                        "Scan the MOD folder next to CR EditSystem.exe and all its subfolders. Restart KCES2 and CRC 3D 3 to apply changes.");
                    shouldScanMod = _ => scanMod.Value;
                }

                CatalogPatches.Apply(harmony, Paths.GameRootPath, shouldScanMod, Logger, isCrc);
            }
            catch (Exception ex)
            {
                harmony.UnpatchSelf();
                Logger.LogError($"Could not patch the catalog loader: {ex}");
            }

            if (!isCrc)
                ComExportPatch.Apply(PluginId, Logger);
        }

        private static bool ReadScanModSetting(string configDirectory, ManualLogSource log)
        {
            string path = Path.Combine(configDirectory, PluginId + ".cfg");
            if (!File.Exists(path))
                path = Path.Combine(configDirectory, LegacyPluginId + ".cfg");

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
}
