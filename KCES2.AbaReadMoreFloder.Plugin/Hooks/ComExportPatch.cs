using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Logging;
using HarmonyLib;

namespace KCES2.AbaReadMoreFloder.Plugin.Hooks;

/// <summary>
/// 修正导出 COM3D2.5 角色时写入的部件说明：原版遇到空说明会写坏数据，这里统一按空字符串写出。
/// Fixes the part-menu description written when exporting a COM3D2.5 character: the stock code corrupts the stream on a null description, so an empty string is written instead.
/// </summary>
internal static class ComExportPatch
{
    /// <summary>
    /// 用独立 Harmony 实例打补丁，失败时只撤销本补丁，不影响目录表加载。
    /// Patches under its own Harmony instance so a failure only rolls back this patch and leaves catalog loading intact.
    /// </summary>
    internal static void Apply(string pluginGuid, ManualLogSource logger)
    {
        var harmony = new Harmony(pluginGuid + ".com-export");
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

    /// <summary>
    /// 把说明字段的写入目标换成空值安全的版本。找不到唯一的写入点时抛异常，由 Apply 统一回滚。
    /// Redirects the description field write to a null-safe version. Throws when the single write site is missing so Apply can roll back.
    /// </summary>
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

    /// <summary>
    /// 说明为 null 时写入空字符串，保持二进制长度字段有效。
    /// Writes an empty string when the description is null so the binary length field stays valid.
    /// </summary>
    private static void WriteDescription(BinaryWriter writer, string description)
    {
        writer.Write(description ?? string.Empty);
    }
}