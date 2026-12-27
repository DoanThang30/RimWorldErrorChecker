using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Xunit;

namespace RimErrorChecker.Tests;

public sealed class HarmonyTargetsTests
{
    private static readonly (string FullType, string Method)[] RequiredTargets =
    {
        ("Verse.Log", "Error"),
        ("Verse.Log", "Warning"),
        ("Verse.Log", "Clear"),
        ("LudeonTK.EditWindow_Log", "DoWindowContents"),
        ("Verse.UIRoot", "UIRootOnGUI"),
        ("Verse.ModContentPack", "LoadDefs"),
        ("Verse.ModContentPack", "LoadPatches"),
        ("Verse.DirectXmlLoader", "XmlAssetsInModFolder"),
        ("Verse.DirectXmlLoader", "DefFromNode"),
        ("Verse.DirectXmlToObjectNew", "DefFromNodeNew"),
        ("Verse.PatchOperation", "Apply")
    };

    [Theory]
    [InlineData("1.6.4871", "net472")]
    [InlineData("1.7.5041", "net10.0")]
    public void AllHarmonyPatchTargetsExistInReferenceAssembly(string packageVersion, string tfm)
    {
        var nugetRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".nuget",
            "packages",
            "krafs.rimworld.ref",
            packageVersion,
            "ref",
            tfm,
            "Assembly-CSharp.dll");

        Assert.True(File.Exists(nugetRoot), $"Expected reference assembly at '{nugetRoot}'.");

        using var fs = File.OpenRead(nugetRoot);
        using var pe = new PEReader(fs);
        var mr = pe.GetMetadataReader();

        var found = new HashSet<(string, string)>();
        foreach (var handle in mr.TypeDefinitions)
        {
            var td = mr.GetTypeDefinition(handle);
            var ns = mr.GetString(td.Namespace);
            var name = mr.GetString(td.Name);
            var full = string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";

            foreach (var mh in td.GetMethods())
            {
                var methodName = mr.GetString(mr.GetMethodDefinition(mh).Name);
                found.Add((full, methodName));
            }
        }

        foreach (var target in RequiredTargets)
        {
            Assert.True(found.Contains(target), $"Missing Harmony target {target.FullType}.{target.Method} in RimWorld {packageVersion} ({tfm}).");
        }
    }

    [Theory]
    [InlineData("1.6.4871", "net472")]
    [InlineData("1.7.5041", "net10.0")]
    public void DefFromNodeNew_HasLoadingAssetParameterInReferenceAssembly(string packageVersion, string tfm)
    {
        var nugetRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".nuget",
            "packages",
            "krafs.rimworld.ref",
            packageVersion,
            "ref",
            tfm,
            "Assembly-CSharp.dll");

        Assert.True(File.Exists(nugetRoot), $"Expected reference assembly at '{nugetRoot}'.");

        using var fs = File.OpenRead(nugetRoot);
        using var pe = new PEReader(fs);
        var mr = pe.GetMetadataReader();

        var foundParam = false;
        foreach (var handle in mr.TypeDefinitions)
        {
            var td = mr.GetTypeDefinition(handle);
            if (mr.GetString(td.Namespace) != "Verse" || mr.GetString(td.Name) != "DirectXmlToObjectNew")
            {
                continue;
            }

            foreach (var mh in td.GetMethods())
            {
                var md = mr.GetMethodDefinition(mh);
                if (mr.GetString(md.Name) != "DefFromNodeNew")
                {
                    continue;
                }

                foreach (var ph in md.GetParameters())
                {
                    if (mr.GetString(mr.GetParameter(ph).Name) == "loadingAsset")
                    {
                        foundParam = true;
                        break;
                    }
                }
            }
        }

        Assert.True(foundParam, $"Expected parameter 'loadingAsset' on Verse.DirectXmlToObjectNew.DefFromNodeNew in RimWorld {packageVersion} ({tfm}).");
    }
}
