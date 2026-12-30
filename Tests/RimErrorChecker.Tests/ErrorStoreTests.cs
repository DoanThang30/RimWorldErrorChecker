using RimErrorChecker.Core;
using RimErrorChecker.Models;
using Xunit;

namespace RimErrorChecker.Tests;

[CollectionDefinition("ErrorStore", DisableParallelization = true)]
public sealed class ErrorStoreCollection { }

[Collection("ErrorStore")]
public sealed class ErrorStoreTests
{
    public ErrorStoreTests()
    {
        ErrorStore.Clear();
        MuteRegistry.ClearAll();
        ErrorStore.ResetTraceBudgetForTests();
    }

    [Fact]
    public void RepeatFastPath_IncrementsCountAndVersionWithoutCreatingDuplicate()
    {
        ErrorStore.RecordCore(ErrorSeverity.Error, "Boom", "trace", null, 1, false, false, null, null, null);
        var versionAfterFirst = ErrorStore.Version;

        var handled = ErrorStore.TryRecordRepeat(ErrorSeverity.Error, "Boom");

        Assert.True(handled);
        Assert.Equal(1, ErrorStore.TotalCount);
        Assert.Equal(1, ErrorStore.ErrorCount);
        Assert.Equal(0, ErrorStore.WarningCount);
        Assert.Equal(2, ErrorStore.GetSnapshot()[0].Count);
        Assert.True(ErrorStore.Version > versionAfterFirst);
    }

    [Fact]
    public void Backfill_SyncsCountWithMaxInsteadOfDoubleCounting()
    {
        ErrorStore.RecordCore(ErrorSeverity.Error, "Startup err", "", null, 3, isBackfill: true, false, null, null, null);
        ErrorStore.RecordCore(ErrorSeverity.Error, "Startup err", "", null, 3, isBackfill: true, false, null, null, null);
        Assert.Equal(3, ErrorStore.GetSnapshot()[0].Count);

        ErrorStore.RecordCore(ErrorSeverity.Error, "Startup err", "", null, 5, isBackfill: true, false, null, null, null);
        Assert.Equal(5, ErrorStore.GetSnapshot()[0].Count);

        ErrorStore.RecordCore(ErrorSeverity.Error, "Startup err", "", null, 2, isBackfill: true, false, null, null, null);
        Assert.Equal(5, ErrorStore.GetSnapshot()[0].Count);
    }

    [Fact]
    public void SelfLogPrefix_AndBlankMessages_AreIgnored()
    {
        ErrorStore.RecordCore(ErrorSeverity.Error, "[RimErrorChecker] internal", "", null, 1, false, false, null, null, null);
        ErrorStore.RecordCore(ErrorSeverity.Warning, "   ", "", null, 1, false, false, null, null, null);

        Assert.Equal(0, ErrorStore.TotalCount);
        Assert.True(ErrorStore.TryRecordRepeat(ErrorSeverity.Error, "[RimErrorChecker] internal"));
    }

    [Fact]
    public void TraceBudget_ThrottlesAfterLimitWithinOneSecondAndResetsNextSecond()
    {
        var t0 = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc).Ticks;

        for (var i = 0; i < ErrorStore.MaxTracesPerSecond; i++)
        {
            Assert.True(ErrorStore.TryConsumeTraceBudget(t0 + i * 100));
        }

        Assert.False(ErrorStore.TryConsumeTraceBudget(t0 + TimeSpan.TicksPerMillisecond * 500));
        Assert.True(ErrorStore.TryConsumeTraceBudget(t0 + TimeSpan.TicksPerSecond + 1));
    }

    [Fact]
    public void RecordCore_EnforcesMaxUniqueEntriesAndPreservesXmlContext()
    {
        for (var i = 0; i < ErrorStore.MaxUniqueEntries + 15; i++)
        {
            ErrorStore.RecordCore(
                ErrorSeverity.Warning,
                $"warn {i}",
                "",
                null,
                1,
                false,
                false,
                sourceFile: "Patches/Test.xml",
                sourceXPath: "Defs/ThingDef",
                attributeAction: null);
        }

        Assert.Equal(ErrorStore.MaxUniqueEntries, ErrorStore.TotalCount);
        Assert.Equal(15, ErrorStore.DroppedUniqueCount);
        var first = ErrorStore.GetSnapshot()[0];
        Assert.Equal("Patches/Test.xml", first.SourceFile);
        Assert.Equal("Defs/ThingDef", first.SourceXPath);

        ErrorStore.Clear();
        Assert.Equal(0, ErrorStore.DroppedUniqueCount);
    }

    [Fact]
    public void SpamRate_TracksActiveHitsPeakAndDecaysAfterTwoSeconds()
    {
        var t0 = new DateTime(2026, 12, 27, 1, 0, 0, DateTimeKind.Utc).Ticks;

        ErrorStore.RecordCore(ErrorSeverity.Error, "LagSpam", "", null, 1, false, false, null, null, null, t0);
        for (var i = 1; i <= 5; i++)
        {
            Assert.True(ErrorStore.TryRecordRepeatAt(ErrorSeverity.Error, "LagSpam", t0 + i * TimeSpan.TicksPerMillisecond * 50));
        }

        var entry = ErrorStore.GetSnapshot()[0];
        Assert.True(entry.IsActiveSpam(t0 + TimeSpan.TicksPerMillisecond * 500));
        Assert.True(entry.PeakHitsPerSecond >= 6f);

        // Still active spam in the 1s..2s grace period after a burst pauses.
        Assert.True(entry.IsActiveSpam(t0 + TimeSpan.TicksPerMillisecond * 1200));
        Assert.True(entry.GetActiveRate(t0 + TimeSpan.TicksPerMillisecond * 1200) >= 6f);

        // Single hit in the next window keeps the previous window rate until that window expires, then drops to 1/s.
        Assert.True(ErrorStore.TryRecordRepeatAt(ErrorSeverity.Error, "LagSpam", t0 + TimeSpan.TicksPerMillisecond * 1400));
        Assert.True(entry.IsActiveSpam(t0 + TimeSpan.TicksPerMillisecond * 1900));
        Assert.Equal(1f, entry.GetActiveRate(t0 + TimeSpan.TicksPerMillisecond * 2600));
        Assert.False(entry.IsActiveSpam(t0 + TimeSpan.TicksPerMillisecond * 2600));

        // Decays to 0 after 2s of silence; peak stays preserved.
        Assert.False(entry.IsActiveSpam(t0 + TimeSpan.TicksPerMillisecond * 3600));
        Assert.Equal(0f, entry.GetActiveRate(t0 + TimeSpan.TicksPerMillisecond * 3600));
        Assert.True(entry.PeakHitsPerSecond >= 6f);
    }

    [Fact]
    public void Backfill_DoesNotTriggerActiveSpam()
    {
        var t0 = new DateTime(2026, 12, 27, 1, 0, 0, DateTimeKind.Utc).Ticks;
        ErrorStore.RecordCore(ErrorSeverity.Error, "OldError", "", null, 50, isBackfill: true, false, null, null, null, t0);

        var entry = ErrorStore.GetSnapshot()[0];
        Assert.False(entry.IsActiveSpam(t0));
        Assert.Equal(0f, entry.GetActiveRate(t0));
    }

    [Fact]
    public void GetLiveSummaryAt_RespectsMuteRegistryAndSpamState()
    {
        var t0 = new DateTime(2026, 12, 27, 1, 0, 0, DateTimeKind.Utc).Ticks;

        ErrorStore.RecordCore(
            ErrorSeverity.Error,
            "NoisyModErr",
            "",
            null,
            1,
            false,
            false,
            null,
            null,
            e => e.BlamedPackageId = "author.noisy",
            t0);
        for (var i = 1; i <= 5; i++)
        {
            ErrorStore.TryRecordRepeatAt(ErrorSeverity.Error, "NoisyModErr", t0 + i * TimeSpan.TicksPerMillisecond * 10);
        }

        ErrorStore.RecordCore(
            ErrorSeverity.Warning,
            "GentleWarn",
            "",
            null,
            1,
            false,
            false,
            null,
            null,
            e => e.BlamedPackageId = "author.other",
            t0);

        ErrorStore.GetLiveSummaryAt(t0 + TimeSpan.TicksPerMillisecond * 200, out var errs, out var warns, out var hasSpam);
        Assert.Equal(1, errs);
        Assert.Equal(1, warns);
        Assert.True(hasSpam);

        MuteRegistry.ToggleModMute("AUTHOR.NOISY");
        ErrorStore.GetLiveSummaryAt(t0 + TimeSpan.TicksPerMillisecond * 200, out errs, out warns, out hasSpam);
        Assert.Equal(0, errs);
        Assert.Equal(1, warns);
        Assert.False(hasSpam);
    }

    [Fact]
    public void GetLiveSummaryAt_IgnoresWarningSpamWhenWarningsExcluded()
    {
        var t0 = new DateTime(2026, 12, 27, 1, 0, 0, DateTimeKind.Utc).Ticks;

        ErrorStore.RecordCore(ErrorSeverity.Error, "QuietErr", "", null, 1, false, false, null, null, null, t0);
        ErrorStore.RecordCore(ErrorSeverity.Warning, "SpamWarn", "", null, 1, false, false, null, null, null, t0);
        for (var i = 1; i <= 5; i++)
        {
            ErrorStore.TryRecordRepeatAt(ErrorSeverity.Warning, "SpamWarn", t0 + i * TimeSpan.TicksPerMillisecond * 10);
        }

        ErrorStore.GetLiveSummaryAt(t0 + TimeSpan.TicksPerMillisecond * 200, out var errs, out var warns, out var hasSpam, includeWarningsInSpam: false);
        Assert.Equal(1, errs);
        Assert.Equal(1, warns);
        Assert.False(hasSpam);

        ErrorStore.GetLiveSummaryAt(t0 + TimeSpan.TicksPerMillisecond * 200, out errs, out warns, out hasSpam, includeWarningsInSpam: true);
        Assert.Equal(1, errs);
        Assert.Equal(1, warns);
        Assert.True(hasSpam);
    }

    [Theory]
    [InlineData(
        "Exception loading def from file Races_Animal.xml: System.ArgumentException: Could not find type named RJW_Onahole.Comps.CompProperties_PawnTransform from node <li />",
        true,
        "Exception loading def: System.ArgumentException: Could not find type named RJW_Onahole.Comps.CompProperties_PawnTransform from node <li />",
        "Races_Animal.xml",
        "files")]
    [InlineData(
        "Mod Leo.PropsDecor has multiple Verse.BuildableDefs named Prop_ShoeRackWomen. Skipping.",
        true,
        "Mod Leo.PropsDecor has multiple Verse.BuildableDefs with duplicate defNames (Skipping).",
        "Prop_ShoeRackWomen",
        "Defs")]
    [InlineData(
        "Could not resolve cross-reference to Verse.ThingDef named Human (wanter=recipeUsers)",
        true,
        "Could not resolve cross-reference to Verse.ThingDef (wanter=recipeUsers).",
        "Human",
        "Defs")]
    [InlineData(
        "Could not resolve cross-reference: No Verse.ThingDef named Megaspider found to give to Verse.RaceProperties Verse.RaceProperties",
        true,
        "Could not resolve cross-reference: Missing Verse.ThingDef for Verse.RaceProperties.",
        "Megaspider",
        "Defs")]
    [InlineData(
        "Config error in Mech_CentipedeBlasterTextures: Mech_CentipedeBlasterTextures has no race",
        true,
        "Config error: no race",
        "Mech_CentipedeBlasterTextures",
        "Defs")]
    [InlineData(
        "Exception in ConfigErrors() of LeatheryStranger: System.NullReferenceException: Object reference not set",
        true,
        "Exception in ConfigErrors(): System.NullReferenceException: Object reference not set",
        "LeatheryStranger",
        "Defs")]
    [InlineData(
        "Error while resolving references for def MapGen_PrisonCellStockpile: System.NullReferenceException: Object reference not set",
        true,
        "Error while resolving references for def: System.NullReferenceException: Object reference not set",
        "MapGen_PrisonCellStockpile",
        "Defs")]
    [InlineData(
        "Parsed 96.25 as int.",
        true,
        "Parsed decimal value as int.",
        "96.25",
        "values")]
    [InlineData(
        "Could not load Texture2D at 'Terrain/Surfaces/PollutionFloorSmooth' in any active mod or in base resources.",
        true,
        "Could not load Texture2D under 'Terrain/Surfaces/...' in any active mod or in base resources.",
        "Terrain/Surfaces/PollutionFloorSmooth",
        "textures")]
    [InlineData(
        "Could not load Texture2D at 'BlankTex' in any active mod or in base resources.",
        true,
        "Could not load Texture2D under 'root/...' in any active mod or in base resources.",
        "BlankTex",
        "textures")]
    [InlineData(
        "Failed to find any textures at Things/Building/BuildingStyles/Totemic/WallLamp/WallLampTotemic while constructing Multi(initPath=Things/Building/BuildingStyles/Totemic/WallLamp/WallLampTotemic)",
        true,
        "Failed to find any textures under 'Things/Building/...'.",
        "Things/Building/BuildingStyles/Totemic/WallLamp/WallLampTotemic",
        "textures")]
    [InlineData(
        "Failed to find any textures at Things/My Mod/Chair while constructing Multi(initPath=Things/My Mod/Chair)",
        true,
        "Failed to find any textures under 'Things/My Mod/...'.",
        "Things/My Mod/Chair",
        "textures")]
    [InlineData(
        "Collection cannot init: No textures found at path Things/Building/GrayStatue",
        true,
        "Collection cannot init: No textures found under 'Things/Building/...'.",
        "Things/Building/GrayStatue",
        "paths")]
    [InlineData(
        "Collection cannot init: No textures found at path Things/My Mod/Tex",
        true,
        "Collection cannot init: No textures found under 'Things/My Mod/...'.",
        "Things/My Mod/Tex",
        "paths")]
    [InlineData(
        "[SerializeDefXML] Building_BaseOnaholeBed.category keeps the C# default but parent 'FurnitureBase' sets 'Building'; the generated XML elides the field, so the parent value silently applies.",
        true,
        "[SerializeDefXML] Fields keep C# default while parent 'FurnitureBase' overrides them (elided in generated XML).",
        "Building_BaseOnaholeBed.category",
        "fields")]
    [InlineData(
        "Adding duplicate PipeSystem.ProcessDef name: VFEFactory_FishingProcess_Fish_Salmon",
        true,
        "Adding duplicate PipeSystem.ProcessDef defNames.",
        "VFEFactory_FishingProcess_Fish_Salmon",
        "Defs")]
    [InlineData(
        "Error while initializing 'sbz_SafeASF' from mod '[sbz] Neat Storage':\nSystem.NullReferenceException: Object reference not set",
        true,
        "Error while initializing Defs from mod '[sbz] Neat Storage'.",
        "sbz_SafeASF",
        "Defs")]
    [InlineData(
        "Exception in JobDriver fixed tick for pawn Graham driver=JobDriver_Masturbate (toilIndex=1) driver.job=(RJW_Masturbate (Job_37502) A = Thing_Human1300 C = (145, 0, 76) Giver = JobGiver_SexDecision [workGiverDef: null])\nSystem.TypeLoadException: Could not load type 'rjw.RJWSettings' from assembly 'RJW, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null'.",
        true,
        "Exception in JobDriver fixed tick (driver=JobDriver_Masturbate, job=RJW_Masturbate): System.TypeLoadException: Could not load type 'rjw.RJWSettings' from assembly 'RJW, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null'.",
        "Graham",
        "pawns")]
    [InlineData(
        "JobDriver threw exception in toil unnamed's initAction for pawn Sappy driver=JobDriver_HaulToContainer (toilIndex=0) driver.job=(HaulToContainer (Job_38454) A = Thing_Steel53453 B = Thing_Blueprint_HeavyBridge54637 C = Thing_Frame_HeavyBridge54847)\nSystem.NullReferenceException: Object reference not set to an instance of an object.",
        true,
        "JobDriver threw exception in toil unnamed's initAction (driver=JobDriver_HaulToContainer, job=HaulToContainer): System.NullReferenceException: Object reference not set to an instance of an object.",
        "Sappy",
        "pawns")]
    [InlineData(
        "Exception ticking Human1234 (at (12, 0, 34)): System.NullReferenceException: Object reference not set",
        true,
        "Exception ticking Human*: System.NullReferenceException: Object reference not set",
        "Human1234",
        "things")]
    [InlineData(
        "Exception while saving CompDeepStorage(parent=Blueprint_ReelStorageSpacerContainerStack58509 at=(130, 0, 86)): System.NullReferenceException: Object reference not set to an instance of an object.",
        true,
        "Exception while saving CompDeepStorage(parent=Blueprint_ReelStorageSpacerContainerStack): System.NullReferenceException: Object reference not set to an instance of an object.",
        "parent=Blueprint_ReelStorageSpacerContainerStack58509 at=(130, 0, 86)",
        "objects")]
    [InlineData(
        "Releasing destroyed thing Thing_Steel53453 for Sappy",
        true,
        "Releasing destroyed thing Thing_Steel* for pawns.",
        "Thing_Steel53453 (Sappy)",
        "instances")]
    [InlineData(
        "Object with load ID Thing_Human52077 is referenced (xml node name: li) but is not deep-saved. This will cause errors during loading.",
        true,
        "Object with load ID Thing_Human* is referenced (xml node name: li) but is not deep-saved. This will cause errors during loading.",
        "Thing_Human52077",
        "objects")]
    [InlineData(
        "[RJW_Onahole] JobGiver_UseOnahole skipped Chinchilla50385: System.TypeLoadException: Could not load type 'rjw.RJWSettings' from assembly 'RJW, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null'.",
        true,
        "[RJW_Onahole] JobGiver_UseOnahole skipped: System.TypeLoadException: Could not load type 'rjw.RJWSettings' from assembly 'RJW, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null'.",
        "Chinchilla50385",
        "targets")]
    [InlineData(
        "Custom one-off log message",
        false,
        "Custom one-off log message",
        null,
        null)]
    public void ErrorPatternNormalizer_HandlesKnownTemplatesAndLeavesOthersRaw(
        string raw,
        bool expectedCollapsed,
        string expectedDisplay,
        string? expectedVariant,
        string? expectedNoun)
    {
        var norm = ErrorPatternNormalizer.Normalize(raw);

        Assert.Equal(expectedCollapsed, norm.IsCollapsed);
        Assert.Equal(expectedDisplay, norm.DisplayMessage);
        Assert.Equal(expectedVariant, norm.VariantLabel);
        Assert.Equal(expectedNoun, norm.VariantNoun);
    }

    [Fact]
    public void PatternCollapsing_GroupsFifteenMissingTypeFilesIntoOneEntryWithSamples()
    {
        for (var i = 0; i < 15; i++)
        {
            var msg = $"Exception loading def from file Races_{i}.xml: System.ArgumentException: Could not find type named RJW_Onahole.Comps.CompProperties_PawnTransform";
            ErrorStore.RecordCore(ErrorSeverity.Error, msg, "trace", null, 1, false, false, null, null, null);
        }

        Assert.Equal(1, ErrorStore.TotalCount);
        var entry = ErrorStore.GetSnapshot()[0];
        Assert.Equal(15, entry.Count);
        Assert.Equal(15, entry.UniqueVariantCount);
        Assert.Equal(CapturedError.MaxSampleVariants, entry.GetSampleVariantsSnapshot().Count);

        var variantsLine = entry.FormatVariantsLine();
        Assert.Contains("Affected files (15):", variantsLine);
        Assert.Contains("(+5 more)", variantsLine);
        Assert.True(entry.MatchesVariantSearch("Races_0.xml"));
        Assert.False(entry.MatchesVariantSearch("DoesNotExist.xml"));
    }

    [Fact]
    public void PatternCollapsing_ReconcilesMultiVariantBackfillAndLiveHitsWithoutDoubleCounting()
    {
        const string animal = "Exception loading def from file Races_Animal.xml: System.ArgumentException: Could not find type named RJW_Onahole.Comps.CompProperties_PawnTransform";
        const string cow = "Exception loading def from file Races_Cow.xml: System.ArgumentException: Could not find type named RJW_Onahole.Comps.CompProperties_PawnTransform";

        ErrorStore.RecordCore(ErrorSeverity.Error, animal, "", null, 23, isBackfill: true, false, null, null, null);
        ErrorStore.RecordCore(ErrorSeverity.Error, cow, "", null, 13, isBackfill: true, false, null, null, null);
        Assert.Equal(1, ErrorStore.TotalCount);
        Assert.Equal(36, ErrorStore.GetSnapshot()[0].Count);
        Assert.Equal(2, ErrorStore.GetSnapshot()[0].UniqueVariantCount);

        // Exact same backfill does not double-count.
        ErrorStore.RecordCore(ErrorSeverity.Error, animal, "", null, 23, isBackfill: true, false, null, null, null);
        ErrorStore.RecordCore(ErrorSeverity.Error, cow, "", null, 13, isBackfill: true, false, null, null, null);
        Assert.Equal(36, ErrorStore.GetSnapshot()[0].Count);

        // Higher repeat count for one variant adds only the delta (+2).
        ErrorStore.RecordCore(ErrorSeverity.Error, animal, "", null, 25, isBackfill: true, false, null, null, null);
        Assert.Equal(38, ErrorStore.GetSnapshot()[0].Count);

        // Live hit followed by backfill with same total count does not double-count.
        Assert.True(ErrorStore.TryRecordRepeat(ErrorSeverity.Error, animal));
        Assert.Equal(39, ErrorStore.GetSnapshot()[0].Count);
        ErrorStore.RecordCore(ErrorSeverity.Error, animal, "", null, 26, isBackfill: true, false, null, null, null);
        Assert.Equal(39, ErrorStore.GetSnapshot()[0].Count);
    }

    [Fact]
    public void PatternCollapsing_PreservesInnerExceptionTraceInStackTrace()
    {
        const string multiLine = "Exception loading def from file Races_Animal.xml: System.ArgumentException: Boom\n[Ref 1234]\n   at SomeMod.BadClass.Ctor()";
        ErrorStore.RecordCore(ErrorSeverity.Error, multiLine, "outer trace", null, 1, false, false, null, null, null);

        var entry = ErrorStore.GetSnapshot()[0];
        Assert.Equal("Exception loading def: System.ArgumentException: Boom", entry.Message);
        Assert.Contains("[Ref 1234]", entry.StackTrace);
        Assert.Contains("outer trace", entry.StackTrace);
    }

    [Fact]
    public void PatternCollapsing_BackfillDoesNotDoubleCountPastVariantCap()
    {
        for (var i = 0; i < 1005; i++)
        {
            var msg = $"Exception loading def from file File_{i}.xml: System.ArgumentException: Missing";
            ErrorStore.RecordCore(ErrorSeverity.Error, msg, "", null, 1, isBackfill: true, false, null, null, null);
        }

        Assert.Equal(1000, ErrorStore.GetSnapshot()[0].Count);

        for (var i = 0; i < 1005; i++)
        {
            var msg = $"Exception loading def from file File_{i}.xml: System.ArgumentException: Missing";
            ErrorStore.RecordCore(ErrorSeverity.Error, msg, "", null, 1, isBackfill: true, false, null, null, null);
        }

        Assert.Equal(1000, ErrorStore.GetSnapshot()[0].Count);
    }

    [Fact]
    public void PatternCollapsing_GroupsSameJobDriverExceptionSeparatesDifferentExceptionsAndMarksOuterStack()
    {
        const string ex1PawnA =
            "Exception in JobDriver fixed tick for pawn Graham driver=JobDriver_Masturbate (toilIndex=1) driver.job=(RJW_Masturbate (Job_37502) A = Thing_Human1300 C = (145, 0, 76))\n" +
            "System.TypeLoadException: Could not load type 'rjw.RJWSettings'.\n" +
            "   at RJW_Onahole.Patches.SexUtility_Patch.CumFilthGenerator_Prefix(Pawn pawn)";

        const string ex1PawnB =
            "Exception in JobDriver fixed tick for pawn Four Eyes driver=JobDriver_Masturbate (toilIndex=1) driver.job=(RJW_Masturbate (Job_38266) A = Thing_Human1244 C = (117, 0, 93))\n" +
            "System.TypeLoadException: Could not load type 'rjw.RJWSettings'.\n" +
            "   at RJW_Onahole.Patches.SexUtility_Patch.CumFilthGenerator_Prefix(Pawn pawn)";

        const string ex2PawnA =
            "Exception in JobDriver fixed tick for pawn Graham driver=JobDriver_Masturbate (toilIndex=1) driver.job=(RJW_Masturbate (Job_39999) A = Thing_Human1300 C = (145, 0, 76))\n" +
            "System.NullReferenceException: Object reference not set to an instance of an object.\n" +
            "   at OtherMod.Patch.Run()";

        ErrorStore.RecordCore(ErrorSeverity.Error, ex1PawnA, "   at Verse.Log.Error(String text)", null, 1, false, false, null, null, null);
        ErrorStore.RecordCore(ErrorSeverity.Error, ex1PawnB, "   at Verse.Log.Error(String text)", null, 1, false, false, null, null, null);
        ErrorStore.RecordCore(ErrorSeverity.Error, ex2PawnA, "   at Verse.Log.Error(String text)", null, 1, false, false, null, null, null);

        Assert.Equal(2, ErrorStore.TotalCount);
        var snapshot = ErrorStore.GetSnapshot();

        var first = snapshot[0];
        Assert.Equal(2, first.Count);
        Assert.Equal(2, first.UniqueVariantCount);
        Assert.Contains("Affected pawns (2): Graham, Four Eyes", first.FormatVariantsLine());
        Assert.Contains(ModAttribution.OuterStackSeparator, first.StackTrace);

        var second = snapshot[1];
        Assert.Equal(1, second.Count);
        Assert.Contains("NullReferenceException", second.Message);
    }
}
