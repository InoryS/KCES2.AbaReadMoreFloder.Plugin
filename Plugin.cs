using System;
using BepInEx;
using HarmonyLib;

namespace KCES2.AbaReadMoreFloder.Plugin
{
    [BepInPlugin(PluginId, "KCES2 Aba Read More Folders", "1.0.0")]
    [BepInProcess("CR EditSystem.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private const string PluginId = "Github.MeidoPromotionAssociation.KCES2.AbaReadMoreFloder.Plugin";

        private void Awake()
        {
            var scanMod = Config.Bind(
                "Scan", "ScanModFolder", true,
                "Scan the MOD folder next to CR EditSystem.exe and all its subfolders. Restart KCES2 to apply changes.");

            var harmony = new Harmony(PluginId);
            try
            {
                CatalogPatches.Apply(harmony, Paths.GameRootPath, scanMod, Logger);
            }
            catch (Exception ex)
            {
                harmony.UnpatchSelf();
                Logger.LogError($"Could not patch the KCES2 catalog loader: {ex}");
            }
        }
    }
}
