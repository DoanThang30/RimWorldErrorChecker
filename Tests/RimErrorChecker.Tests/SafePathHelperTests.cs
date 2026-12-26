using RimErrorChecker.Core;
using Xunit;

namespace RimErrorChecker.Tests;

public sealed class SafePathHelperTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _otherDir;
    private readonly string _tempFile;

    public SafePathHelperTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RimErrorChecker_SafePath_{Guid.NewGuid():N}");
        _otherDir = Path.Combine(Path.GetTempPath(), $"RimErrorChecker_Other_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        Directory.CreateDirectory(_otherDir);
        _tempFile = Path.Combine(_tempDir, "not_a_folder.exe");
        File.WriteAllText(_tempFile, "test");
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
        try { if (Directory.Exists(_otherDir)) Directory.Delete(_otherDir, recursive: true); } catch { }
    }

    [Fact]
    public void TryBuildAllowedFolderUri_AllowsExactActiveModDirectory()
    {
        var ok = SafePathHelper.TryBuildAllowedFolderUri(_tempDir, new[] { _tempDir }, out var uri);

        Assert.True(ok);
        Assert.StartsWith("file:///", uri);
        Assert.EndsWith("/", uri);
    }

    [Fact]
    public void TryBuildAllowedFolderUri_AllowsTrailingSeparatorMatch()
    {
        var withSlash = _tempDir + Path.DirectorySeparatorChar;
        var ok = SafePathHelper.TryBuildAllowedFolderUri(withSlash, new[] { _tempDir }, out var uri);

        Assert.True(ok);
        Assert.StartsWith("file:///", uri);
    }

    [Fact]
    public void TryBuildAllowedFolderUri_RejectsDirectoryOutsideAllowedRoots()
    {
        var ok = SafePathHelper.TryBuildAllowedFolderUri(_otherDir, new[] { _tempDir }, out var uri);

        Assert.False(ok);
        Assert.Equal(string.Empty, uri);
    }

    [Fact]
    public void TryBuildAllowedFolderUri_RejectsRegularFile()
    {
        var ok = SafePathHelper.TryBuildAllowedFolderUri(_tempFile, new[] { _tempDir, _tempFile }, out var uri);

        Assert.False(ok);
        Assert.Equal(string.Empty, uri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://example.com")]
    [InlineData("cmd.exe /c calc")]
    public void TryBuildAllowedFolderUri_RejectsInvalidOrNonFolderInputs(string? input)
    {
        var ok = SafePathHelper.TryBuildAllowedFolderUri(input, new[] { _tempDir, input }, out var uri);

        Assert.False(ok);
        Assert.Equal(string.Empty, uri);
    }
}
