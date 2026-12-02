using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Logging;
using HarmonyLib;

namespace KCES2.AbaReadMoreFloder.Plugin
{
    internal static class ComExportPatch
    {
        internal static void Apply(string pluginId, ManualLogSource logger)
        {
            var harmony = new Harmony(pluginId + ".com-export");
            try
            {
                var exportType = Type.GetType("ExportCM, Assembly-CSharp");
                var resourceRef = exportType == null ? null : AccessTools.DeclaredMethod(exportType, "ResourceRef");
                if (resourceRef == null)
                    throw new MissingMethodException("ExportCM", "ResourceRef");

                harmony.Patch(resourceRef, transpiler: new HarmonyMethod(typeof(ComExportPatch), nameof(PatchDescriptionWrite)));
            }
            catch (Exception ex)
            {
                harmony.UnpatchSelf();
                logger.LogWarning($"Could not patch the COM3D2 export menu writer: {ex}");
            }
        }

        private static IEnumerable<CodeInstruction> PatchDescriptionWrite(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var descriptionIndex = code.FindIndex(instruction => instruction.opcode == OpCodes.Ldfld &&
                instruction.operand is FieldInfo field && field.DeclaringType.FullName == "Parts.Menu" && field.Name == "infoText");
            var writeString = AccessTools.Method(typeof(BinaryWriter), nameof(BinaryWriter.Write), new[] { typeof(string) });
            if (descriptionIndex < 0 || descriptionIndex + 1 >= code.Count || !code[descriptionIndex + 1].Calls(writeString))
                throw new InvalidOperationException("The write for Parts.Menu.infoText could not be located.");

            var write = code[descriptionIndex + 1];
            write.opcode = OpCodes.Call;
            write.operand = AccessTools.DeclaredMethod(typeof(ComExportPatch), nameof(WriteDescription));
            return code;
        }

        private static void WriteDescription(BinaryWriter writer, string description)
        {
            writer.Write(description ?? string.Empty);
        }
    }
}
