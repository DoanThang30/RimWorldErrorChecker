using System;
using System.Collections.Generic;
using System.Linq;
using RimErrorChecker.Models;
using Verse;

namespace RimErrorChecker.Core;

internal readonly struct FixModContext
{
    public string PackageId { get; }
    public bool IsOfficial { get; }
    public bool VersionCompatible { get; }
    public IReadOnlyList<string> UnsatisfiedDependencies { get; }
    public IReadOnlyList<string> ActiveIncompatibilities { get; }

    public FixModContext(
        string packageId,
        bool isOfficial,
        bool versionCompatible,
        IReadOnlyList<string>? unsatisfiedDependencies = null,
        IReadOnlyList<string>? activeIncompatibilities = null)
    {
        PackageId = packageId;
        IsOfficial = isOfficial;
        VersionCompatible = versionCompatible;
        UnsatisfiedDependencies = unsatisfiedDependencies ?? Array.Empty<string>();
        ActiveIncompatibilities = activeIncompatibilities ?? Array.Empty<string>();
    }
}

public static class FixAdvisor
{
    public static void PopulateFixes(CapturedError error, ModContentPack? mod)
    {
        FixModContext? ctx = null;
        var meta = mod?.ModMetaData;

        if (meta != null)
        {
            List<string>? missingDeps = null;
            List<string>? activeIncompats = null;
            List<ModContentPack>? activeMods = null;
            try
            {
                activeMods = LoadedModManager.RunningModsListForReading?.ToList();
            }
            catch
            {
                // Ignore active mod list lookup failures.
            }

            try
            {
                var loadedIds = new List<string>();
                var loadedNames = new List<string>();
                if (activeMods != null)
                {
                    foreach (var activeMod in activeMods)
                    {
                        if (activeMod == null)
                        {
                            continue;
                        }

                        if (!string.IsNullOrWhiteSpace(activeMod.PackageId))
                        {
                            loadedIds.Add(activeMod.PackageId);
                        }

                        if (!string.IsNullOrWhiteSpace(activeMod.PackageIdPlayerFacing))
                        {
                            loadedIds.Add(activeMod.PackageIdPlayerFacing);
                        }

                        if (!string.IsNullOrWhiteSpace(activeMod.Name))
                        {
                            loadedNames.Add(activeMod.Name);
                        }
                    }
                }

                missingDeps = FilterLoadedDependencies(meta.UnsatisfiedDependencies(), loadedIds, loadedNames);
            }
            catch
            {
                // Ignore metadata inspection failures.
            }

            try
            {
                var incompatList = meta.IncompatibleWith;
                if (incompatList != null && incompatList.Count > 0 && activeMods != null)
                {
                    activeIncompats = new List<string>();
                    foreach (var incompatId in incompatList)
                    {
                        if (string.IsNullOrWhiteSpace(incompatId))
                        {
                            continue;
                        }

                        var conflict = activeMods.FirstOrDefault(m =>
                            m != null &&
                            (string.Equals(m.PackageId, incompatId, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(m.PackageIdPlayerFacing, incompatId, StringComparison.OrdinalIgnoreCase)));

                        if (conflict != null)
                        {
                            activeIncompats.Add($"{conflict.Name} ({conflict.PackageIdPlayerFacing})");
                        }
                    }
                }
            }
            catch
            {
                // Ignore incompatibility check failures.
            }

            ctx = new FixModContext(
                meta.PackageIdPlayerFacing,
                meta.Official,
                meta.VersionCompatible,
                missingDeps,
                activeIncompats);
        }

        PopulateFixesFromContext(error, ctx);
    }

    internal static List<string> FilterLoadedDependencies(
        IEnumerable<string>? unsatisfied,
        IEnumerable<string>? loadedPackageIds,
        IEnumerable<string>? loadedModNames)
    {
        var result = new List<string>();
        if (unsatisfied == null)
        {
            return result;
        }

        var loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (loadedPackageIds != null)
        {
            foreach (var id in loadedPackageIds)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    loaded.Add(id);
                }
            }
        }

        if (loadedModNames != null)
        {
            foreach (var name in loadedModNames)
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    loaded.Add(name);
                }
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dep in unsatisfied)
        {
            if (string.IsNullOrWhiteSpace(dep))
            {
                continue;
            }

            if (!loaded.Contains(dep) && seen.Add(dep))
            {
                result.Add(dep);
            }
        }

        return result;
    }

    internal static void PopulateFixesFromContext(CapturedError error, FixModContext? ctx)
    {
        var fixes = new List<string>();
        var isUnknown = string.IsNullOrWhiteSpace(error.BlamedPackageId) ||
                        string.Equals(error.BlamedPackageId, "unknown", StringComparison.OrdinalIgnoreCase);
        var target = !isUnknown ? error.BlamedPackageId : "this mod";

        var combined = $"{error.Message}\n{error.StackTrace}";

        // 0. Fatal play-data abort causing RimWorld to reset ModsConfig mid-load.
        if (ContainsAny(combined, "Caught exception while loading play data") &&
            ContainsAny(combined, "Resetting mods config"))
        {
            AddUnique(
                fixes,
                $"Play data loading aborted on an unhandled exception in '{target}', causing RimWorld to reset ModsConfig mid-load. Fix or disable '{target}' first — downstream missing-texture and DefaultStuffFor errors are likely cascading symptoms.");
        }

        // 1. Multi-mod Harmony patch conflict (live-only insight RimSort can't see).
        if (error.ConflictingHarmonyMods.Count >= 2)
        {
            AddUnique(
                fixes,
                $"Multiple mods patch the failing method: {string.Join(", ", error.ConflictingHarmonyMods)}. Try reordering them or disabling one at a time to confirm the conflict.");
        }

        // 2. Binary / API / .NET 10 mismatch.
        if (ContainsAny(
                combined,
                "MissingMethodException",
                "MissingFieldException",
                "TypeLoadException",
                "MethodAccessException",
                "FileNotFoundException",
                "BadImageFormatException"))
        {
            AddUnique(
                fixes,
                $"'{target}' calls a method, field, or type that changed in this RimWorld version (e.g., 1.7 / .NET 10) or a dependency library. Update '{target}' and its frameworks (e.g., Harmony).");
        }

        // 3. XML patch failure (with exact live SourceFile / XPath when available).
        if (!string.IsNullOrEmpty(error.SourceXPath) ||
            ContainsAny(combined, "PatchOperation", "Failed to find", "XPath", "XML error"))
        {
            if (!string.IsNullOrEmpty(error.SourceFile) || !string.IsNullOrEmpty(error.SourceXPath))
            {
                var location = !string.IsNullOrEmpty(error.SourceFile) ? $"'{error.SourceFile}'" : "a patch file";
                var xpathNote = !string.IsNullOrEmpty(error.SourceXPath) ? $" (xpath: {error.SourceXPath})" : string.Empty;
                AddUnique(
                    fixes,
                    $"Patch in {location}{xpathNote} for '{target}' failed to apply. Check that the target Def exists, wasn't removed by another mod, or requires an optional DLC/mod.");
            }
            else
            {
                AddUnique(
                    fixes,
                    $"An XML patch involving '{target}' failed to match its target node. Check whether another mod removed or altered the Def, or if an optional DLC/mod is missing.");
            }
        }

        // 4a. Missing C# type / class (ignore harmless Scribe rename fallbacks).
        var isScribeFallback = combined.ContainsIgnoreCase("Trying to use ") &&
                               combined.ContainsIgnoreCase(" instead");
        if (!isScribeFallback &&
            ContainsAny(combined, "Could not find type", "Could not find a type", "Could not find class", "Could not find a class"))
        {
            AddUnique(
                fixes,
                $"A Def or XML patch references a missing C# class for '{target}'. This usually means '{target}' is missing a compatible DLL for this RimWorld version (e.g., 1.7 / .NET 10), failed to load its assembly, or requires a disabled C# framework mod.");
        }

        // 4b. Unresolved Def cross-reference.
        if (ContainsAny(combined, "Could not resolve cross-reference"))
        {
            AddUnique(
                fixes,
                $"A Def reference failed to resolve for '{target}'. Check whether an earlier 'Exception loading def' prevented the target Def from loading, verify required dependencies are enabled above it, or check if a mod was removed mid-save.");
        }

        // 5. Duplicate Def / XML node.
        if (ContainsAny(combined, "Duplicate defName", "Duplicate XML node", "has multiple ", "Adding duplicate "))
        {
            AddUnique(
                fixes,
                $"Duplicate definition detected involving '{target}'. Make sure you don't have both a local and Steam Workshop copy enabled, overlapping version folders in LoadFolders.xml, or two mods defining the same defName.");
        }

        // 6. Common runtime null / index / key exceptions.
        if (ContainsAny(
                combined,
                "NullReferenceException",
                "IndexOutOfRangeException",
                "ArgumentOutOfRangeException",
                "KeyNotFoundException"))
        {
            AddUnique(
                fixes,
                $"Runtime reference/bounds error in '{target}'. This is commonly caused by a mod bug, stale save data from removed/updated mods, or a conflict with another mod modifying the same object.");
        }

        // 7. Lightweight blamed-mod metadata context (version compat / missing deps / active incompats).
        if (ctx.HasValue)
        {
            var meta = ctx.Value;
            if (!meta.IsOfficial && !meta.VersionCompatible)
            {
                AddUnique(
                    fixes,
                    $"'{meta.PackageId}' is not marked compatible with this RimWorld version in About.xml. Check for an update or replace it.");
            }

            if (meta.UnsatisfiedDependencies.Count > 0)
            {
                AddUnique(
                    fixes,
                    $"Missing/unsatisfied dependency for '{meta.PackageId}': {string.Join(", ", meta.UnsatisfiedDependencies)}. Enable and load it above this mod.");
            }

            foreach (var conflict in meta.ActiveIncompatibilities)
            {
                AddUnique(
                    fixes,
                    $"Declared incompatibility: '{meta.PackageId}' conflicts with active mod '{conflict}'. Remove one of them.");
            }
        }

        // 8. Default fallback.
        if (fixes.Count == 0)
        {
            if (isUnknown)
            {
                AddUnique(
                    fixes,
                    "No specific mod was automatically identified. Inspect the error message/stack trace or fix earlier 'Likely Root Causes' errors first, as many unattributed errors are cascading symptoms.");
            }
            else
            {
                AddUnique(
                    fixes,
                    $"Use 'Copy PackageId' to find and disable '{target}' in RimSort (or 'Open Mod Folder' to inspect it) on a test save to confirm.");
            }
        }

        error.SuggestedFixes = fixes;
    }

    private static bool ContainsAny(string source, params string[] terms)
    {
        foreach (var term in terms)
        {
            if (source.ContainsIgnoreCase(term))
            {
                return true;
            }
        }

        return false;
    }

    private static void AddUnique(List<string> list, string message)
    {
        if (!list.Contains(message, StringComparer.Ordinal))
        {
            list.Add(message);
        }
    }
}
