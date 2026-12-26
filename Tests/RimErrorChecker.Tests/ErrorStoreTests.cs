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
        var first = ErrorStore.GetSnapshot()[0];
        Assert.Equal("Patches/Test.xml", first.SourceFile);
        Assert.Equal("Defs/ThingDef", first.SourceXPath);
    }
}
