using RimErrorChecker.Models;
using Xunit;

namespace RimErrorChecker.Tests;

public sealed class HarmonyConflictTests
{
    [Fact]
    public void ClassifyRisk_ReturnsHighForTranspilerOrThreeMods()
    {
        var withTranspiler = new[]
        {
            new HarmonyPatchParticipant { PackageId = "mod.a", PatchKind = "Transpiler" },
            new HarmonyPatchParticipant { PackageId = "mod.b", PatchKind = "Postfix" }
        };
        Assert.Equal(HarmonyConflictRisk.High, HarmonyConflictInfo.ClassifyRisk(withTranspiler, 2));

        var threeMods = new[]
        {
            new HarmonyPatchParticipant { PackageId = "mod.a", PatchKind = "Postfix" },
            new HarmonyPatchParticipant { PackageId = "mod.b", PatchKind = "Postfix" },
            new HarmonyPatchParticipant { PackageId = "mod.c", PatchKind = "Postfix" }
        };
        Assert.Equal(HarmonyConflictRisk.High, HarmonyConflictInfo.ClassifyRisk(threeMods, 3));
    }

    [Fact]
    public void ClassifyRisk_ReturnsMediumForMultiPrefixOrPrefixPostfixMix()
    {
        var twoPrefixes = new[]
        {
            new HarmonyPatchParticipant { PackageId = "mod.a", PatchKind = "Prefix" },
            new HarmonyPatchParticipant { PackageId = "mod.b", PatchKind = "Prefix" }
        };
        Assert.Equal(HarmonyConflictRisk.Medium, HarmonyConflictInfo.ClassifyRisk(twoPrefixes, 2));

        var mixed = new[]
        {
            new HarmonyPatchParticipant { PackageId = "mod.a", PatchKind = "InnerPrefix" },
            new HarmonyPatchParticipant { PackageId = "mod.b", PatchKind = "Finalizer" }
        };
        Assert.Equal(HarmonyConflictRisk.Medium, HarmonyConflictInfo.ClassifyRisk(mixed, 2));
    }

    [Fact]
    public void ClassifyRisk_ReturnsLowForPostfixesOnly()
    {
        var postfixes = new[]
        {
            new HarmonyPatchParticipant { PackageId = "mod.a", PatchKind = "Postfix" },
            new HarmonyPatchParticipant { PackageId = "mod.b", PatchKind = "Postfix" }
        };
        Assert.Equal(HarmonyConflictRisk.Low, HarmonyConflictInfo.ClassifyRisk(postfixes, 2));
    }
}
