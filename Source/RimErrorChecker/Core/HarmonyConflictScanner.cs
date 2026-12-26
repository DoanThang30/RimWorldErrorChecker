using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimErrorChecker.Models;

namespace RimErrorChecker.Core;

public static class HarmonyConflictScanner
{
    public static List<HarmonyConflictInfo> ScanActiveConflicts()
    {
        var conflicts = new List<HarmonyConflictInfo>();

        IEnumerable<MethodBase>? methods;
        try
        {
            methods = Harmony.GetAllPatchedMethods();
        }
        catch
        {
            return conflicts;
        }

        if (methods == null)
        {
            return conflicts;
        }

        foreach (var method in methods)
        {
            if (method == null)
            {
                continue;
            }

            Patches? info;
            try
            {
                info = Harmony.GetPatchInfo(method);
            }
            catch
            {
                continue;
            }

            if (info == null)
            {
                continue;
            }

            var participants = new List<HarmonyPatchParticipant>();
            var distinctMods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            AddGroup(info.Prefixes, "Prefix", participants, distinctMods);
            AddGroup(info.Postfixes, "Postfix", participants, distinctMods);
            AddGroup(info.Transpilers, "Transpiler", participants, distinctMods);
            AddGroup(info.Finalizers, "Finalizer", participants, distinctMods);
#if RW17
            AddGroup(info.InnerPrefixes, "InnerPrefix", participants, distinctMods);
            AddGroup(info.InnerPostfixes, "InnerPostfix", participants, distinctMods);
            AddGroup(info.InnerFinalizers, "InnerFinalizer", participants, distinctMods);
#endif

            if (distinctMods.Count < 2)
            {
                continue;
            }

            var targetType = method.DeclaringType?.FullName ?? method.DeclaringType?.Name ?? "UnknownType";
            var targetMethod = $"{targetType}.{method.Name}";

            conflicts.Add(new HarmonyConflictInfo
            {
                TargetType = targetType,
                MethodName = method.Name,
                TargetMethod = targetMethod,
                Risk = HarmonyConflictInfo.ClassifyRisk(participants, distinctMods.Count),
                DistinctModIds = distinctMods.OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList(),
                Patches = participants
                    .OrderByDescending(p => p.Priority)
                    .ThenBy(p => p.PatchKind, StringComparer.Ordinal)
                    .ThenBy(p => p.PackageId, StringComparer.OrdinalIgnoreCase)
                    .ToList()
            });
        }

        return conflicts
            .OrderByDescending(c => c.Risk)
            .ThenByDescending(c => c.DistinctModIds.Count)
            .ThenBy(c => c.TargetMethod, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void AddGroup(
        IReadOnlyCollection<Patch>? patches,
        string kind,
        List<HarmonyPatchParticipant> participants,
        HashSet<string> distinctMods)
    {
        if (patches == null)
        {
            return;
        }

        foreach (var patch in patches)
        {
            if (patch == null || string.Equals(patch.owner, RimErrorCheckerMod.HarmonyId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var (packageId, modName) = ModAttribution.ResolvePatchOwner(patch);
            if (string.Equals(packageId, RimErrorCheckerMod.HarmonyId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            distinctMods.Add(packageId);
            participants.Add(new HarmonyPatchParticipant
            {
                PackageId = packageId,
                ModName = modName,
                PatchKind = kind,
                PatchMethodName = patch.PatchMethod != null
                    ? $"{patch.PatchMethod.DeclaringType?.Name ?? "?"}.{patch.PatchMethod.Name}"
                    : "?",
                Priority = patch.priority
            });
        }
    }
}
