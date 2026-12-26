using RimErrorChecker.Core;
using Xunit;

namespace RimErrorChecker.Tests;

public sealed class ModAttributionTests
{
    [Theory]
    [InlineData("Config error in MyCool_Sword: invalid stat", "MyCool_Sword")]
    [InlineData("Could not resolve cross-reference to Verse.ThingDef named Missing_Gun", "Missing_Gun")]
    [InlineData("Duplicate defName in XML: Shared_Def-1", "Shared_Def-1")]
    [InlineData("Error parsing defName: 'Custom_Armor'", "Custom_Armor")]
    public void ExtractDefNames_FindsExpectedIdentifiers(string message, string expected)
    {
        var names = ModAttribution.ExtractDefNames(message);
        Assert.Contains(expected, names);
    }

    [Fact]
    public void MatchesModPathText_HandlesBothSlashStylesAndModsFolder()
    {
        Assert.True(ModAttribution.MatchesModPathText(
            @"Loading C:\Games\RimWorld\Mods\CoolMod\Defs\Items.xml",
            "C:/Games/RimWorld/Mods/CoolMod",
            "CoolMod"));

        Assert.True(ModAttribution.MatchesModPathText(
            "Loading /opt/rimworld/Mods/CoolMod/Patches/Fix.xml",
            null,
            "CoolMod"));

        Assert.False(ModAttribution.MatchesModPathText(
            "Loading /opt/rimworld/Mods/OtherMod/Defs/Items.xml",
            "/opt/rimworld/Mods/CoolMod",
            "CoolMod"));
    }

    [Fact]
    public void TraceReferencesAssembly_MatchesQualifiedCallsAndIgnoresShortNames()
    {
        Assert.True(ModAttribution.TraceReferencesAssembly("at CoolMod.CompFoo.CompTick()", "CoolMod"));
        Assert.True(ModAttribution.TraceReferencesAssembly("error in CoolMod assembly", "CoolMod"));
        Assert.False(ModAttribution.TraceReferencesAssembly("at Ab.Foo()", "Ab"));
        Assert.False(ModAttribution.TraceReferencesAssembly("at Vanilla.Pawn.Tick()", "CoolMod"));
    }
}
