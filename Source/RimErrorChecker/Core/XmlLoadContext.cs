using System;
using HarmonyLib;
using Verse;

namespace RimErrorChecker.Core;

internal static class XmlLoadContext
{
    internal struct Snapshot
    {
        public ModContentPack? Mod;
        public string? SourceFile;
        public string? XPath;
    }

    [ThreadStatic]
    private static ModContentPack? _currentMod;

    [ThreadStatic]
    private static string? _currentSourceFile;

    [ThreadStatic]
    private static string? _currentXPath;

    public static Snapshot Current => new()
    {
        Mod = _currentMod,
        SourceFile = _currentSourceFile,
        XPath = _currentXPath
    };

    public static Snapshot Push(ModContentPack? mod, string? sourceFile = null, string? xpath = null)
    {
        var previous = Current;
        if (mod != null)
        {
            _currentMod = mod;
        }

        if (!string.IsNullOrEmpty(sourceFile))
        {
            _currentSourceFile = sourceFile;
        }

        if (!string.IsNullOrEmpty(xpath))
        {
            _currentXPath = xpath;
        }

        return previous;
    }

    public static void Restore(Snapshot previous)
    {
        _currentMod = previous.Mod;
        _currentSourceFile = previous.SourceFile;
        _currentXPath = previous.XPath;
    }
}

[HarmonyPatch(typeof(ModContentPack), nameof(ModContentPack.LoadDefs))]
internal static class ModContentPackLoadDefsPatch
{
    [HarmonyPrefix]
    public static void Prefix(ModContentPack __instance, out XmlLoadContext.Snapshot __state)
    {
        try
        {
            __state = XmlLoadContext.Push(__instance);
        }
        catch
        {
            __state = default;
        }
    }

    [HarmonyFinalizer]
    public static Exception? Finalizer(Exception? __exception, XmlLoadContext.Snapshot __state)
    {
        try
        {
            XmlLoadContext.Restore(__state);
        }
        catch
        {
            // Never disrupt RimWorld XML loading.
        }

        return __exception;
    }
}

[HarmonyPatch(typeof(ModContentPack), "LoadPatches")]
internal static class ModContentPackLoadPatchesPatch
{
    [HarmonyPrefix]
    public static void Prefix(ModContentPack __instance, out XmlLoadContext.Snapshot __state)
    {
        try
        {
            __state = XmlLoadContext.Push(__instance);
        }
        catch
        {
            __state = default;
        }
    }

    [HarmonyFinalizer]
    public static Exception? Finalizer(Exception? __exception, XmlLoadContext.Snapshot __state)
    {
        try
        {
            XmlLoadContext.Restore(__state);
        }
        catch
        {
            // Never disrupt RimWorld patch loading.
        }

        return __exception;
    }
}

[HarmonyPatch(typeof(DirectXmlLoader), nameof(DirectXmlLoader.XmlAssetsInModFolder))]
internal static class DirectXmlLoaderAssetsPatch
{
    [HarmonyPrefix]
    public static void Prefix(ModContentPack mod, out XmlLoadContext.Snapshot __state)
    {
        try
        {
            __state = XmlLoadContext.Push(mod);
        }
        catch
        {
            __state = default;
        }
    }

    [HarmonyFinalizer]
    public static Exception? Finalizer(Exception? __exception, XmlLoadContext.Snapshot __state)
    {
        try
        {
            XmlLoadContext.Restore(__state);
        }
        catch
        {
            // Never disrupt RimWorld XML loading.
        }

        return __exception;
    }
}

[HarmonyPatch(typeof(DirectXmlLoader), nameof(DirectXmlLoader.DefFromNode))]
internal static class DirectXmlLoaderDefFromNodePatch
{
    [HarmonyPrefix]
    public static void Prefix(LoadableXmlAsset? loadingAsset, out XmlLoadContext.Snapshot __state)
    {
        try
        {
            __state = XmlLoadContext.Push(loadingAsset?.mod, loadingAsset?.FullFilePath);
        }
        catch
        {
            __state = default;
        }
    }

    [HarmonyFinalizer]
    public static Exception? Finalizer(Exception? __exception, XmlLoadContext.Snapshot __state)
    {
        try
        {
            XmlLoadContext.Restore(__state);
        }
        catch
        {
            // Never disrupt RimWorld Def loading.
        }

        return __exception;
    }
}

[HarmonyPatch(typeof(DirectXmlToObjectNew), nameof(DirectXmlToObjectNew.DefFromNodeNew))]
internal static class DirectXmlToObjectNewDefFromNodeNewPatch
{
    [HarmonyPrefix]
    public static void Prefix(LoadableXmlAsset? loadingAsset, out XmlLoadContext.Snapshot __state)
    {
        try
        {
            __state = XmlLoadContext.Push(loadingAsset?.mod, loadingAsset?.FullFilePath);
        }
        catch
        {
            __state = default;
        }
    }

    [HarmonyFinalizer]
    public static Exception? Finalizer(Exception? __exception, XmlLoadContext.Snapshot __state)
    {
        try
        {
            XmlLoadContext.Restore(__state);
        }
        catch
        {
            // Never disrupt RimWorld Def loading.
        }

        return __exception;
    }
}

[HarmonyPatch(typeof(PatchOperation), nameof(PatchOperation.Apply))]
internal static class PatchOperationApplyPatch
{
    private static readonly System.Reflection.FieldInfo? XPathField = AccessTools.Field(typeof(PatchOperationPathed), "xpath");

    [HarmonyPrefix]
    public static void Prefix(PatchOperation __instance, out XmlLoadContext.Snapshot __state)
    {
        try
        {
            var sourceFile = __instance?.sourceFile;
            var xpath = __instance is PatchOperationPathed pathed
                ? XPathField?.GetValue(pathed) as string
                : null;
            var mod = XmlLoadContext.Current.Mod;
            if (mod == null && !string.IsNullOrEmpty(sourceFile))
            {
                mod = ModAttribution.FindModByPath(sourceFile);
            }

            __state = XmlLoadContext.Push(mod, sourceFile, xpath);
        }
        catch
        {
            __state = default;
        }
    }

    [HarmonyFinalizer]
    public static Exception? Finalizer(Exception? __exception, XmlLoadContext.Snapshot __state)
    {
        try
        {
            XmlLoadContext.Restore(__state);
        }
        catch
        {
            // Never disrupt RimWorld PatchOperation execution.
        }

        return __exception;
    }
}
