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
    [InlineData("Error while resolving references for def MapGen_PrisonCellStockpile: System.NullReferenceException", "MapGen_PrisonCellStockpile")]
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

    [Fact]
    public void TraceReferencesAssembly_DoesNotMatchSystemPrivateCoreLibAndMatchesDynamicSerializerFrames()
    {
        Assert.False(ModAttribution.TraceReferencesAssembly(
            "at System.Threading.Thread.StartCallback() in System.Private.CoreLib.dll:token 0x6003e7e+0x0",
            "CoreLib"));
        Assert.False(ModAttribution.TraceReferencesAssembly("at MyCoreLib.Foo()", "CoreLib"));
        Assert.True(ModAttribution.TraceReferencesAssembly(
            "at Verse.DirectXmlToObjectNew.DummyTypeToHoldDynamicMethods.ParseAndSetListField_AriandelLibrary_AnimFw_Core_AnimFacingKey(Object, FieldInfo, XmlNode, Type)",
            "AriandelLibrary"));
    }

    [Theory]
    [InlineData("Verse.Log", "Error", true)]
    [InlineData("Verse.PlayDataLoader", "DoPlayLoad", true)]
    [InlineData("Verse.DirectXmlToObjectNew", "DefFromNodeNew", true)]
    [InlineData("Verse.DirectXmlCrossRefLoader+<>c__DisplayClass16_0", "<ResolveAllWantedCrossReferences>b__0", true)]
    [InlineData("Verse.DefDatabase`1", "AddAllInMods", true)]
    [InlineData("System.Threading.Thread", "Start", true)]
    [InlineData("RimWorld.Pawn_HealthTracker", "MakeDowned", false)]
    [InlineData("Verse.Pawn", "Tick", false)]
    [InlineData("MyMod.Patch", "Prefix", false)]
    public void IsInfrastructureMethod_ClassifiesCorrectly(string typeFullName, string methodName, bool expected)
    {
        Assert.Equal(expected, ModAttribution.IsInfrastructureMethod(typeFullName, methodName));
    }

    [Theory]
    [InlineData("Mod rim.job.world.onahole.ext has multiple Verse.BodyDefs named Onahole_Mimic. Skipping.", "rim.job.world.onahole.ext")]
    [InlineData("Mod Leo.PropsDecor has multiple Verse.BuildableDefs named Prop_ShoeRackWomen. Skipping.", "Leo.PropsDecor")]
    [InlineData("Config error in Something: no race", null)]
    public void ExtractExplicitModPackageId_ParsesDuplicateDefMessages(string message, string? expected)
    {
        Assert.Equal(expected, ModAttribution.ExtractExplicitModPackageId(message));
    }

    [Fact]
    public void MissingTypeHelpers_ExtractNamespaceAndMeaningfulTokens()
    {
        var typeName = ModAttribution.ExtractMissingTypeName(
            "Exception loading def from file Races_Animal.xml: System.ArgumentException: Could not find type named RJW_Onahole.Comps.CompProperties_PawnTransform from node <li />");
        Assert.Equal("RJW_Onahole.Comps.CompProperties_PawnTransform", typeName);

        var rootNs = ModAttribution.ExtractRootNamespace(typeName);
        Assert.Equal("RJW_Onahole", rootNs);

        var tokens = ModAttribution.ExtractMeaningfulTypeTokens(rootNs);
        Assert.Equal(new[] { "Onahole" }, tokens);

        Assert.Null(ModAttribution.ExtractRootNamespace("Verse.ThingDef"));
        Assert.Null(ModAttribution.ExtractRootNamespace("RimWorld.CompProperties"));
        Assert.Empty(ModAttribution.ExtractMeaningfulTypeTokens("Vanilla_Framework"));
    }
}
