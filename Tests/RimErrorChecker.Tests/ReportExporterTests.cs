using RimErrorChecker.Core;
using RimErrorChecker.Models;
using Xunit;

namespace RimErrorChecker.Tests;

public sealed class ReportExporterTests
{
    [Fact]
    public void BuildUniqueReportFileName_FormatsTimestampAndAvoidsCollisions()
    {
        var stamp = new DateTime(2026, 12, 27, 1, 2, 3, DateTimeKind.Utc);
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var first = ReportExporter.BuildUniqueReportFileName(stamp, existing.Contains);
        existing.Add(first);
        var second = ReportExporter.BuildUniqueReportFileName(stamp, existing.Contains);
        existing.Add(second);
        var third = ReportExporter.BuildUniqueReportFileName(stamp, existing.Contains);

        Assert.Equal("RimErrorChecker_20261227_010203.md", first);
        Assert.Equal("RimErrorChecker_20261227_010203_2.md", second);
        Assert.Equal("RimErrorChecker_20261227_010203_3.md", third);

        foreach (var name in new[] { first, second, third })
        {
            Assert.Equal(Path.GetFileName(name), name);
            Assert.DoesNotContain("..", name);
            Assert.DoesNotContain("/", name);
            Assert.DoesNotContain("\\", name);
        }
    }

    [Fact]
    public void BuildErrorReport_SummarizesRootCausesOrdersModsFirstDedupsTracesAndNotesDrops()
    {
        const string sharedTrace = "at Verse.DirectXmlToObjectNew.DefFromNodeNew()";
        var items = new List<CapturedError>
        {
            new()
            {
                Severity = ErrorSeverity.Error,
                BlamedPackageId = "Ludeon.RimWorld",
                BlamedModName = "Core / Unattributed",
                Message = "Could not resolve cross-reference to Verse.ThingDef named Human",
                Count = 50,
                StackTrace = sharedTrace
            },
            new()
            {
                Severity = ErrorSeverity.Error,
                BlamedPackageId = "unknown",
                BlamedModName = "Unknown",
                Message = "Config error in Blindhealer: no race",
                Count = 2
            },
            new()
            {
                Severity = ErrorSeverity.Error,
                BlamedPackageId = "rim.job.world.onahole.ext",
                BlamedModName = "Onahole Ext",
                Message = "Exception loading def: Could not find type named RJW_Onahole.Comps.CompProperties_PawnTransform",
                Count = 4,
                StackTrace = sharedTrace
            },
            new()
            {
                Severity = ErrorSeverity.Error,
                BlamedPackageId = "Leo.PropsDecor",
                BlamedModName = "Props Decor",
                Message = "Mod Leo.PropsDecor has multiple Verse.BuildableDefs named Prop_Chair. Skipping.",
                Count = 1,
                StackTrace = sharedTrace
            }
        };

        var report = ReportBuilder.BuildErrorReport(items, droppedUniqueCount: 12);

        Assert.Contains("12 additional unique entries were dropped", report);
        Assert.Contains("## Likely Root Causes", report);
        Assert.Contains("RJW_Onahole.Comps.CompProperties_PawnTransform", report);
        Assert.Contains("**Duplicate Defs** in `Leo.PropsDecor`", report);
        Assert.Contains("**Cascading secondary symptoms**", report);

        var modIdx = report.IndexOf("## Onahole Ext", StringComparison.Ordinal);
        var coreIdx = report.IndexOf("## Core / Unattributed", StringComparison.Ordinal);
        var unknownIdx = report.IndexOf("## Unknown", StringComparison.Ordinal);
        Assert.True(modIdx >= 0 && coreIdx > modIdx && unknownIdx > coreIdx);

        Assert.Contains("Stack trace (`Trace #1`):", report);
        Assert.Contains("Stack trace: same as `Trace #1`", report);
    }

    [Fact]
    public void BuildErrorReport_PrintsAffectedVariantsAndUsesVariantCountsInRootCauses()
    {
        var collapsedMissingType = new CapturedError
        {
            Severity = ErrorSeverity.Error,
            BlamedPackageId = "rim.job.world.onahole.ext",
            BlamedModName = "Onahole Ext",
            Message = "Exception loading def: Could not find type named RJW_Onahole.Comps.CompProperties_PawnTransform"
        };
        collapsedMissingType.Count = 30;
        collapsedMissingType.RecordOccurrence("m1", "Races_Animal.xml", "files", 15, isBackfill: true);
        collapsedMissingType.RecordOccurrence("m2", "Races_Cow.xml", "files", 10, isBackfill: true);
        collapsedMissingType.RecordOccurrence("m3", "Races_Special.xml", "files", 5, isBackfill: true);

        var collapsedDup = new CapturedError
        {
            Severity = ErrorSeverity.Error,
            BlamedPackageId = "Leo.PropsDecor",
            BlamedModName = "Props Decor",
            Message = "Mod Leo.PropsDecor has multiple Verse.BuildableDefs with duplicate defNames (Skipping).",
            Count = 2
        };
        collapsedDup.RecordOccurrence("d1", "Prop_A", "Defs", 1, isBackfill: true);
        collapsedDup.RecordOccurrence("d2", "Prop_B", "Defs", 1, isBackfill: true);

        var report = ReportBuilder.BuildErrorReport(new[] { collapsedMissingType, collapsedDup });

        Assert.Contains("Affected files (3): Races_Animal.xml, Races_Cow.xml, Races_Special.xml", report);
        Assert.Contains("broke **3** Def load entries (**30** total hits)", report);
        Assert.Contains("**Duplicate Defs** in `Leo.PropsDecor` — **2** duplicate Def entries.", report);
    }

    [Fact]
    public void BuildErrorReport_SurfacesFatalAbortFirstGroupsMissingTypesByModAndCountsAddingDuplicate()
    {
        var items = new List<CapturedError>
        {
            new()
            {
                Severity = ErrorSeverity.Warning,
                BlamedPackageId = "OskarPotocki.VanillaFactionsExpanded.Core",
                BlamedModName = "Vanilla Expanded Framework",
                Message = "Caught exception while loading play data but there are active mods other than Core. Resetting mods config and trying again.",
                Count = 1
            },
            new()
            {
                Severity = ErrorSeverity.Error,
                BlamedPackageId = "rjw.sexslavecraft.TieJinVer",
                BlamedModName = "RJW-SexSlaveCraft",
                Message = "Could not find a type named SexSlaveCraft.TypeOne",
                Count = 2
            },
            new()
            {
                Severity = ErrorSeverity.Error,
                BlamedPackageId = "rjw.sexslavecraft.TieJinVer",
                BlamedModName = "RJW-SexSlaveCraft",
                Message = "Could not find a type named SexSlaveCraft.TypeTwo",
                Count = 3
            },
            new()
            {
                Severity = ErrorSeverity.Error,
                BlamedPackageId = "VanillaExpanded.VFEFactory",
                BlamedModName = "VFE Factory",
                Message = "Adding duplicate PipeSystem.ProcessDef name: VFEFactory_FishingProcess_Fish_Salmon",
                Count = 1
            }
        };

        var report = ReportBuilder.BuildErrorReport(items);

        var fatalIdx = report.IndexOf("**Fatal load abort** in `OskarPotocki.VanillaFactionsExpanded.Core`", StringComparison.Ordinal);
        var missingIdx = report.IndexOf("**Missing C# types** in `rjw.sexslavecraft.TieJinVer` (2 types, e.g. `SexSlaveCraft.TypeOne`, `SexSlaveCraft.TypeTwo`)", StringComparison.Ordinal);
        var dupIdx = report.IndexOf("**Duplicate Defs** in `VanillaExpanded.VFEFactory`", StringComparison.Ordinal);

        Assert.True(fatalIdx >= 0);
        Assert.True(missingIdx > fatalIdx);
        Assert.True(dupIdx > missingIdx);
    }

    [Fact]
    public void BuildErrorReport_OmitsCascadingSectionWhenNoRootCauseExists()
    {
        var items = new List<CapturedError>
        {
            new()
            {
                Severity = ErrorSeverity.Error,
                BlamedPackageId = "author.mymod",
                BlamedModName = "My Mod",
                Message = "Could not load Texture2D under 'UI/Icons/...' in any active mod or in base resources.",
                Count = 1
            }
        };

        var report = ReportBuilder.BuildErrorReport(items);

        Assert.DoesNotContain("## Likely Root Causes", report);
        Assert.DoesNotContain("Cascading secondary symptoms", report);
    }
}
