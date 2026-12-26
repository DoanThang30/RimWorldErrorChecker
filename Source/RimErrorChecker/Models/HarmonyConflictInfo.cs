using System;
using System.Collections.Generic;

namespace RimErrorChecker.Models;

public enum HarmonyConflictRisk
{
    Low = 1,
    Medium = 2,
    High = 3
}

public sealed class HarmonyPatchParticipant
{
    public string PackageId { get; set; } = "unknown";
    public string ModName { get; set; } = "Unknown";
    public string PatchKind { get; set; } = "Patch";
    public string PatchMethodName { get; set; } = string.Empty;
    public int Priority { get; set; }
}

public sealed class HarmonyConflictInfo
{
    public string TargetMethod { get; set; } = string.Empty;
    public string TargetType { get; set; } = string.Empty;
    public string MethodName { get; set; } = string.Empty;
    public HarmonyConflictRisk Risk { get; set; } = HarmonyConflictRisk.Low;
    public List<string> DistinctModIds { get; set; } = new();
    public List<HarmonyPatchParticipant> Patches { get; set; } = new();

    public static HarmonyConflictRisk ClassifyRisk(
        IReadOnlyList<HarmonyPatchParticipant>? patches,
        int distinctModCount)
    {
        if (distinctModCount >= 3)
        {
            return HarmonyConflictRisk.High;
        }

        var prefixCount = 0;
        var hasPostfixOrFinalizer = false;

        if (patches != null)
        {
            for (var i = 0; i < patches.Count; i++)
            {
                var kind = patches[i].PatchKind;
                if (string.Equals(kind, "Transpiler", StringComparison.OrdinalIgnoreCase))
                {
                    return HarmonyConflictRisk.High;
                }

                if (kind != null && kind.IndexOf("Prefix", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    prefixCount++;
                }
                else if (kind != null &&
                         (kind.IndexOf("Postfix", StringComparison.OrdinalIgnoreCase) >= 0 ||
                          kind.IndexOf("Finalizer", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    hasPostfixOrFinalizer = true;
                }
            }
        }

        if (prefixCount >= 2 || (prefixCount >= 1 && hasPostfixOrFinalizer))
        {
            return HarmonyConflictRisk.Medium;
        }

        return HarmonyConflictRisk.Low;
    }
}
