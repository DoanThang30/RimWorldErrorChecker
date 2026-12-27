using RimErrorChecker.Core;
using RimErrorChecker.Models;
using Xunit;

namespace RimErrorChecker.Tests;

public sealed class FixAdvisorTests
{
    [Fact]
    public void PopulateFixes_FlagsHarmonyConflict()
    {
        var err = new CapturedError
        {
            BlamedPackageId = "author.modA",
            Message = "Error during tick",
            ConflictingHarmonyMods = new() { "author.modA", "author.modB" }
        };

        FixAdvisor.PopulateFixesFromContext(err, null);

        Assert.Contains(err.SuggestedFixes, f => f.Contains("author.modA") && f.Contains("author.modB"));
    }

    [Fact]
    public void PopulateFixes_FlagsXmlPatchWithExactFileAndXPath()
    {
        var err = new CapturedError
        {
            BlamedPackageId = "author.patchmod",
            Message = "PatchOperationReplace failed",
            SourceFile = "Patches/Weapons.xml",
            SourceXPath = "Defs/ThingDef[defName=\"Gun_Pistol\"]"
        };

        FixAdvisor.PopulateFixesFromContext(err, null);

        Assert.Contains(err.SuggestedFixes, f =>
            f.Contains("Patches/Weapons.xml") &&
            f.Contains("Defs/ThingDef[defName=\"Gun_Pistol\"]"));
    }

    [Fact]
    public void PopulateFixes_FlagsBinaryMismatchAndNullRef()
    {
        var binary = new CapturedError
        {
            BlamedPackageId = "author.oldmod",
            Message = "System.MissingMethodException: method not found"
        };
        FixAdvisor.PopulateFixesFromContext(binary, null);
        Assert.Contains(binary.SuggestedFixes, f => f.Contains("1.7 / .NET 10"));

        var nre = new CapturedError
        {
            BlamedPackageId = "author.bugmod",
            Message = "System.NullReferenceException: Object reference not set"
        };
        FixAdvisor.PopulateFixesFromContext(nre, null);
        Assert.Contains(nre.SuggestedFixes, f => f.Contains("Runtime reference/bounds error"));
    }

    [Fact]
    public void PopulateFixes_IncludesMetadataWarningsAndFallback()
    {
        var err = new CapturedError
        {
            BlamedPackageId = "author.outdated",
            Message = "Something odd happened"
        };
        var ctx = new FixModContext(
            "author.outdated",
            isOfficial: false,
            versionCompatible: false,
            unsatisfiedDependencies: new[] { "brrainz.harmony" },
            activeIncompatibilities: new[] { "BadMod (author.badmod)" });

        FixAdvisor.PopulateFixesFromContext(err, ctx);

        Assert.Contains(err.SuggestedFixes, f => f.Contains("not marked compatible"));
        Assert.Contains(err.SuggestedFixes, f => f.Contains("brrainz.harmony"));
        Assert.Contains(err.SuggestedFixes, f => f.Contains("BadMod (author.badmod)"));

        var unknown = new CapturedError { BlamedPackageId = "author.mystery", Message = "Custom log line" };
        FixAdvisor.PopulateFixesFromContext(unknown, null);
        Assert.Contains(unknown.SuggestedFixes, f => f.Contains("Copy PackageId"));
    }

    [Fact]
    public void PopulateFixes_FlagsMissingTypeAndHasMultipleDuplicateDefs()
    {
        var missingType = new CapturedError
        {
            BlamedPackageId = "rim.job.world.onahole.ext",
            Message = "Could not find type named RJW_Onahole.Comps.CompProperties_PawnTransform"
        };
        FixAdvisor.PopulateFixesFromContext(missingType, null);
        Assert.Contains(missingType.SuggestedFixes, f => f.Contains("missing a compatible DLL") || f.Contains("missing C# class"));

        var duplicateDef = new CapturedError
        {
            BlamedPackageId = "Leo.PropsDecor",
            Message = "Mod Leo.PropsDecor has multiple Verse.BuildableDefs named Prop_ShoeRackWomen. Skipping."
        };
        FixAdvisor.PopulateFixesFromContext(duplicateDef, null);
        Assert.Contains(duplicateDef.SuggestedFixes, f => f.Contains("Duplicate definition detected"));
    }
}
