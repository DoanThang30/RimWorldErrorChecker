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

    [Fact]
    public void FilterLoadedDependencies_RequiresDependencyLoadedAboveTarget()
    {
        var activeMods = new[]
        {
            ("brrainz.harmony", "brrainz.harmony", "Harmony", 0),
            ("OskarPotocki.VanillaFactionsExpanded.Core", "OskarPotocki.VanillaFactionsExpanded.Core", "Vanilla Expanded Framework", 25)
        };

        // Target at loadOrder 10: Harmony (0) is above (satisfied), VEF (25) is below (still unsatisfied!).
        var filtered = FixAdvisor.FilterLoadedDependencies(
            new[] { "Harmony", "brrainz.harmony", "OskarPotocki.VanillaFactionsExpanded.Core", "Missing.Dep", "missing.dep" },
            activeMods,
            targetLoadOrder: 10);

        Assert.Equal(new[] { "OskarPotocki.VanillaFactionsExpanded.Core", "Missing.Dep" }, filtered);

        // Target at loadOrder 30: both Harmony (0) and VEF (25) are above.
        var filteredBelow = FixAdvisor.FilterLoadedDependencies(
            new[] { "Harmony", "OskarPotocki.VanillaFactionsExpanded.Core", "Missing.Dep" },
            activeMods,
            targetLoadOrder: 30);

        Assert.Equal(new[] { "Missing.Dep" }, filteredBelow);
    }

    [Fact]
    public void PopulateFixes_HandlesArticleAMissingTypeScribeFallbackAddingDuplicateFatalAbortAndUnknown()
    {
        var missingTypeA = new CapturedError
        {
            BlamedPackageId = "rjw.sexslavecraft.TieJinVer",
            Message = "Could not find a type named SexSlaveCraft.ThoughtWorker_SSCCultureMood"
        };
        FixAdvisor.PopulateFixesFromContext(missingTypeA, null);
        Assert.Contains(missingTypeA.SuggestedFixes, f => f.Contains("missing C# class"));

        var scribeFallback = new CapturedError
        {
            BlamedPackageId = "rim.job.world",
            Message = "Could not find class rjw.RJWSettings while resolving node ModSettings. Trying to use rjw.Settings.RJWSettings instead."
        };
        FixAdvisor.PopulateFixesFromContext(scribeFallback, null);
        Assert.DoesNotContain(scribeFallback.SuggestedFixes, f => f.Contains("missing C# class"));

        var addDup = new CapturedError
        {
            BlamedPackageId = "VanillaExpanded.VFEFactory",
            Message = "Adding duplicate PipeSystem.ProcessDef name: VFEFactory_FishingProcess_Fish_Salmon"
        };
        FixAdvisor.PopulateFixesFromContext(addDup, null);
        Assert.Contains(addDup.SuggestedFixes, f => f.Contains("Duplicate definition detected"));

        var fatalAbort = new CapturedError
        {
            BlamedPackageId = "OskarPotocki.VanillaFactionsExpanded.Core",
            Message = "Caught exception while loading play data but there are active mods other than Core. Resetting mods config and trying again."
        };
        FixAdvisor.PopulateFixesFromContext(fatalAbort, null);
        Assert.Contains(fatalAbort.SuggestedFixes, f => f.Contains("Play data loading aborted"));

        var unknown = new CapturedError
        {
            BlamedPackageId = "unknown",
            Message = "MatFrom with null sourceTex."
        };
        FixAdvisor.PopulateFixesFromContext(unknown, null);
        Assert.Contains(unknown.SuggestedFixes, f => f.Contains("No specific mod was automatically identified"));
        Assert.DoesNotContain(unknown.SuggestedFixes, f => f.Contains("disable 'this mod' in RimSort"));
    }
}
