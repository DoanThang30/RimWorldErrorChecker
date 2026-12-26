using RimErrorChecker.Core;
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
}
