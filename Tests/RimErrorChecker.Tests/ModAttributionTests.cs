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
    [InlineData("Verse.Log", true)]
    [InlineData("Verse.PlayDataLoader", true)]
    [InlineData("Verse.DirectXmlToObjectNew", true)]
    [InlineData("Verse.DirectXmlCrossRefLoader+<>c__DisplayClass16_0", true)]
    [InlineData("Verse.DefDatabase`1", true)]
    [InlineData("RimWorld.DefGenerator", true)]
    [InlineData("System.Threading.Thread", true)]
    [InlineData("RimWorld.Pawn_HealthTracker", false)]
    [InlineData("Verse.Pawn", false)]
    [InlineData("MyMod.Patch", false)]
    public void IsInfrastructureMethod_ClassifiesCorrectly(string typeFullName, bool expected)
    {
        Assert.Equal(expected, ModAttribution.IsInfrastructureMethod(typeFullName));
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

    [Fact]
    public void ExtractMissingTypeName_MatchesArticleAAndIgnoresScribeFallback()
    {
        Assert.Equal(
            "SexSlaveCraft.ThoughtWorker_SSCCultureMood",
            ModAttribution.ExtractMissingTypeName("Could not find a type named SexSlaveCraft.ThoughtWorker_SSCCultureMood"));

        Assert.Null(ModAttribution.ExtractMissingTypeName(
            "Could not find class rjw.RJWSettings while resolving node ModSettings. Trying to use rjw.Settings.RJWSettings instead."));
    }

    [Fact]
    public void StripHarmonyPatchFooter_RemovesPatchEntriesAndPreventsFalseAttribution()
    {
        const string trace =
            "   at Verse.Log.Warning(String text) in Assembly-CSharp.dll:token 0x6000687+0x87\n" +
            "   at Verse.LoadedModManager.ParseAndProcessXML()\n" +
            "    - PREFIX ordpus.logafterdeferror: Verse.Log.Warning <- Void LogAfterDefError.Log_Warning:Prefix(String text)\n" +
            "    - TRANSPILER bs.postinheritanceoperation: Verse.LoadedModManager.ParseAndProcessXML <- IEnumerable`1 PostInheritanceOperation.XmlInheritanceResolvePostfix:Transpiler()";

        var stripped = ModAttribution.StripHarmonyPatchFooter(trace);
        Assert.Contains("Verse.Log.Warning", stripped);
        Assert.DoesNotContain("LogAfterDefError", stripped);
        Assert.DoesNotContain("PostInheritanceOperation", stripped);

        Assert.False(ModAttribution.TraceReferencesAssembly(trace, "LogAfterDefError"));
        Assert.False(ModAttribution.TraceReferencesAssembly(trace, "PostInheritanceOperation"));
    }

    [Fact]
    public void ExtractEmbeddedStackTrace_ExtractsInnerFramesAndStripsHarmonyFooter()
    {
        const string message =
            "Caught exception while loading play data but there are active mods other than Core. Resetting mods config and trying again.\n" +
            "The exception was: System.NullReferenceException: Object reference not set\n" +
            "   at RimWorld.StatExtension.GetStatValueAbstract() in Assembly-CSharp.dll\n" +
            "   at VEF.Pawns.VanillaExpandedFramework_ThingDefGenerator_Corpses_ImpliedCorpseDefs_Patch.Postfix() in VEF.dll\n" +
            "    - POSTFIX OskarPotocki.VEF: RimWorld.ThingDefGenerator_Corpses.GenerateCorpseDef <- Void SomePatch:Handle()\n" +
            "    - PREFIX ordpus.logafterdeferror: Verse.Log.Warning <- Void LogAfterDefError.Log_Warning:Prefix()";

        var embedded = ModAttribution.ExtractEmbeddedStackTrace(message);
        Assert.Contains("VEF.Pawns.VanillaExpandedFramework_ThingDefGenerator_Corpses_ImpliedCorpseDefs_Patch.Postfix()", embedded);
        Assert.DoesNotContain("LogAfterDefError", embedded);
        Assert.DoesNotContain("- POSTFIX", embedded);
        Assert.True(ModAttribution.TraceReferencesAssembly(embedded, "VEF"));
    }

    [Theory]
    [InlineData(
        "[Loading Progress] Could not execute post-long-event action Verse.BuildableDef.PostLoad from RimWorld, working on content from 'Alpha Memes' (Sarg.AlphaMemes). Loading Progress only runs this action on the game's behalf.",
        "Sarg.AlphaMemes")]
    [InlineData(
        "[Loading Progress] Could not execute post-long-event action Verse.BuildableDef.PostLoad from RimWorld, working on content from 'Ideology' (Ludeon.RimWorld.Ideology). Loading Progress only runs this action on the game's behalf.",
        "Ludeon.RimWorld.Ideology")]
    [InlineData(
        "Unrelated error message",
        null)]
    public void ExtractLoadingProgressContentPackageId_ParsesContentOwner(string message, string? expected)
    {
        Assert.Equal(expected, ModAttribution.ExtractLoadingProgressContentPackageId(message));
    }

    [Fact]
    public void ExtractRootNamespace_AllowsThreeLetterModNamespaces()
    {
        Assert.Equal("VEF", ModAttribution.ExtractRootNamespace("VEF.CustomComp"));
        Assert.Equal("rjw", ModAttribution.ExtractRootNamespace("rjw.SomeType"));
    }

    [Fact]
    public void FindFirstReferencedAssembly_FollowsFrameOrderAndRespectsFilter()
    {
        const string trace =
            "   at RJW_Onahole.DefXmlSerializer.WarnOnElidedInheritedDefaults() in RJW_Onahole.dll:token 0x60001bf+0xd0\n" +
            "   at ilyvion.LoadingProgress.CallingAssembly.Run() in ilyvion.LoadingProgress.dll:token 0x6000045+0x1b\n" +
            "    - PREFIX ordpus.logafterdeferror: Verse.Log.Warning <- Void LogAfterDefError.Log_Warning:Prefix()";

        // Even though LoadingProgress appears first in the candidate list (earlier load order), RJW_Onahole is the top frame.
        var candidates = new[] { "ilyvion.LoadingProgress", "RJW_Onahole", "LogAfterDefError" };
        Assert.Equal("RJW_Onahole", ModAttribution.FindFirstReferencedAssembly(trace, candidates));

        Assert.Equal(
            "ilyvion.LoadingProgress",
            ModAttribution.FindFirstReferencedAssembly(
                trace,
                candidates,
                asm => !string.Equals(asm, "RJW_Onahole", StringComparison.OrdinalIgnoreCase)));

        Assert.Null(ModAttribution.FindFirstReferencedAssembly(
            "    - PREFIX ordpus.logafterdeferror: Verse.Log.Warning <- Void LogAfterDefError.Log_Warning:Prefix()",
            candidates));
    }
}
