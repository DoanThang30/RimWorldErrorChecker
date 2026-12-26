using RimErrorChecker.Core;
using RimErrorChecker.Models;
using Xunit;

namespace RimErrorChecker.Tests;

[Collection("ErrorStore")]
public sealed class MuteRegistryTests
{
    public MuteRegistryTests()
    {
        MuteRegistry.ClearAll();
    }

    [Fact]
    public void ToggleModMute_IsCaseInsensitiveAndUpdatesVersion()
    {
        var startVersion = MuteRegistry.Version;

        Assert.True(MuteRegistry.ToggleModMute("Author.MyMod"));
        Assert.True(MuteRegistry.IsModMuted("author.mymod"));
        Assert.Equal(1, MuteRegistry.MutedModCount);
        Assert.True(MuteRegistry.Version > startVersion);

        Assert.False(MuteRegistry.ToggleModMute("AUTHOR.MYMOD"));
        Assert.False(MuteRegistry.IsModMuted("Author.MyMod"));
        Assert.Equal(0, MuteRegistry.MutedModCount);
    }

    [Fact]
    public void ToggleErrorMute_AndIsMuted_MatchEitherKeyOrMod()
    {
        var entry = new CapturedError
        {
            Key = "2|Some spam",
            BlamedPackageId = "author.coolmod"
        };

        Assert.False(MuteRegistry.IsMuted(entry));

        MuteRegistry.ToggleErrorMute(entry.Key);
        Assert.True(MuteRegistry.IsMuted(entry));
        Assert.True(MuteRegistry.IsErrorMuted(entry.Key));

        MuteRegistry.ToggleErrorMute(entry.Key);
        Assert.False(MuteRegistry.IsMuted(entry));

        MuteRegistry.ToggleModMute("author.coolmod");
        Assert.True(MuteRegistry.IsMuted(entry));
    }

    [Fact]
    public void LoadExportAndClearAll_RoundTripCleanly()
    {
        MuteRegistry.LoadFrom(
            new[] { "mod.b", "mod.a", "  ", "MOD.A" },
            new[] { "2|err2", "1|warn1", "" });

        Assert.Equal(new[] { "mod.a", "mod.b" }, MuteRegistry.ExportModIds());
        Assert.Equal(new[] { "1|warn1", "2|err2" }, MuteRegistry.ExportErrorKeys());

        MuteRegistry.ClearAll();
        Assert.Equal(0, MuteRegistry.MutedModCount);
        Assert.Equal(0, MuteRegistry.MutedErrorCount);
    }
}
