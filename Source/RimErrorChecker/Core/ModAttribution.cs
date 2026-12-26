using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using RimErrorChecker.Models;
using Verse;

namespace RimErrorChecker.Core;

public static class ModAttribution
{
    private const string SelfPackageId = "jgraham.rimerrorchecker";
    private const string CorePackageId = "Ludeon.RimWorld";

    private static readonly object CacheSync = new();
    private static readonly Assembly SelfAssembly = typeof(ModAttribution).Assembly;

    private static readonly Regex[] DefNameRegexes =
    {
        new(@"Config error in ([A-Za-z0-9_\-]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase),
        new(@"Could not resolve cross-reference[^:\r\n]*named\s+([A-Za-z0-9_\-]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase),
        new(@"defName\s*[:=]\s*'?""?([A-Za-z0-9_\-]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase),
        new(@"Duplicate defName[^:\r\n]*:\s*([A-Za-z0-9_\-]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase)
    };

    private static CacheSnapshot? _cache;

    private sealed class CacheSnapshot
    {
        public Dictionary<Assembly, ModContentPack> ByAssembly { get; } = new();
        public Dictionary<string, ModContentPack> ByAssemblyName { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ModContentPack> ByPackageId { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ModContentPack> ByDefName { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<ModContentPack> NonOfficialMods { get; } = new();
    }

    public static void RebuildCaches()
    {
        var snapshot = BuildSnapshot();
        lock (CacheSync)
        {
            _cache = snapshot;
        }
    }

    public static ModContentPack? FindModByPackageId(string? packageId)
    {
        if (string.IsNullOrWhiteSpace(packageId))
        {
            return null;
        }

        var cache = GetCache();
        return cache.ByPackageId.TryGetValue(packageId!, out var mod) ? mod : null;
    }

    public static ModContentPack? FindModByPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var cache = GetCache();
        foreach (var mod in cache.NonOfficialMods)
        {
            if (MatchesModPathText(path!, mod.RootDir, mod.FolderName))
            {
                return mod;
            }
        }

        return null;
    }

    internal static List<string> ExtractDefNames(string? message)
    {
        var results = new List<string>();
        if (string.IsNullOrEmpty(message))
        {
            return results;
        }

        foreach (var regex in DefNameRegexes)
        {
            var matches = regex.Matches(message);
            foreach (Match match in matches)
            {
                if (match.Success && match.Groups.Count >= 2)
                {
                    var name = match.Groups[1].Value;
                    if (!string.IsNullOrEmpty(name) && !results.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        results.Add(name);
                    }
                }
            }
        }

        return results;
    }

    internal static bool MatchesModPathText(string? searchText, string? rootDir, string? folderName)
    {
        if (string.IsNullOrEmpty(searchText))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(rootDir) && rootDir!.Length >= 6)
        {
            var rootForward = rootDir.Replace('\\', '/');
            var rootBack = rootDir.Replace('/', '\\');

            if (searchText.ContainsIgnoreCase(rootForward) ||
                searchText.ContainsIgnoreCase(rootBack))
            {
                return true;
            }
        }

        if (!string.IsNullOrWhiteSpace(folderName) && folderName!.Length >= 4)
        {
            if (searchText.ContainsIgnoreCase($"Mods/{folderName}/") ||
                searchText.ContainsIgnoreCase($"Mods\\{folderName}\\"))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool TraceReferencesAssembly(string? stackTrace, string? assemblyName)
    {
        if (string.IsNullOrEmpty(stackTrace) || string.IsNullOrEmpty(assemblyName) || assemblyName!.Length < 4)
        {
            return false;
        }

        return stackTrace.ContainsIgnoreCase($"{assemblyName}.") ||
               stackTrace.ContainsIgnoreCase($"in {assemblyName}");
    }

    public static ModContentPack? Attribute(CapturedError error, StackTrace? liveTrace, ModContentPack? xmlMod = null)
    {
        var cache = GetCache();
        ModContentPack? blamedMod = null;
        var conflictingOwners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Tier 0: Active XML / PatchOperation load context.
        var activeXmlMod = xmlMod;
        if (activeXmlMod == null && !string.IsNullOrEmpty(error.SourceFile))
        {
            activeXmlMod = FindModByPath(error.SourceFile);
        }

        if (activeXmlMod != null && !IsIgnoredMod(activeXmlMod))
        {
            var reason = !string.IsNullOrEmpty(error.SourceXPath)
                ? $"PatchOperation in '{error.SourceFile}' (xpath: {error.SourceXPath})"
                : (!string.IsNullOrEmpty(error.SourceFile)
                    ? $"XML/Def load in '{error.SourceFile}'"
                    : $"Active mod XML/Def load for '{activeXmlMod.FolderName}'");

            ApplyBlame(error, activeXmlMod, BlameConfidence.High, reason);
            return activeXmlMod;
        }

        // Tier 1 & Tier 2: Inspect live stack frames for direct assembly hits and Harmony patches.
        if (liveTrace != null)
        {
            StackFrame[]? frames = null;
            try
            {
                frames = liveTrace.GetFrames();
            }
            catch
            {
                // Ignore reflection/stack frame errors.
            }

            if (frames != null)
            {
                string? harmonyOwner = null;
                MethodBase? harmonyTarget = null;
                ModContentPack? harmonyMod = null;

                foreach (var frame in frames)
                {
                    MethodBase? frameMethod = null;
                    try
                    {
                        frameMethod = frame.GetMethod();
                    }
                    catch
                    {
                        continue;
                    }

                    if (frameMethod == null)
                    {
                        continue;
                    }

                    // Tier 1: Direct non-official, non-self mod assembly frame.
                    if (blamedMod == null)
                    {
                        var declaringType = frameMethod.DeclaringType;
                        var asm = declaringType?.Assembly;
                        if (asm != null && asm != SelfAssembly && cache.ByAssembly.TryGetValue(asm, out var directMod) && !IsIgnoredMod(directMod))
                        {
                            blamedMod = directMod;
                            ApplyBlame(
                                error,
                                directMod,
                                BlameConfidence.High,
                                $"Assembly stack frame: {asm.GetName().Name} ({declaringType?.Name ?? "?"}.{frameMethod.Name})");
                        }
                    }

                    // Tier 2: Check Harmony patches on the original method (and record multi-mod conflicts).
                    MethodBase? origMethod = null;
                    Patches? patchInfo = null;
                    try
                    {
                        origMethod = Harmony.GetOriginalMethodFromStackframe(frame) ?? frameMethod;
                        if (origMethod != null)
                        {
                            patchInfo = Harmony.GetPatchInfo(origMethod);
                        }
                    }
                    catch
                    {
                        continue;
                    }

                    if (patchInfo == null || origMethod == null)
                    {
                        continue;
                    }

                    var methodPatchMods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var patch in EnumeratePatches(patchInfo))
                    {
                        if (patch == null || string.Equals(patch.owner, RimErrorCheckerMod.HarmonyId, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var patchMod = ResolvePatchMod(patch, cache);
                        if (patchMod != null && IsIgnoredMod(patchMod))
                        {
                            continue;
                        }

                        var ownerLabel = patchMod != null
                            ? patchMod.PackageIdPlayerFacing
                            : (string.IsNullOrWhiteSpace(patch.owner) ? "unknown" : patch.owner);

                        methodPatchMods.Add(ownerLabel);

                        if (harmonyMod == null && patchMod != null)
                        {
                            harmonyMod = patchMod;
                            harmonyOwner = ownerLabel;
                            harmonyTarget = origMethod;
                        }
                    }

                    if (methodPatchMods.Count >= 2)
                    {
                        foreach (var owner in methodPatchMods)
                        {
                            conflictingOwners.Add(owner);
                        }
                    }
                }

                error.ConflictingHarmonyMods = conflictingOwners.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();

                if (blamedMod != null)
                {
                    return blamedMod;
                }

                if (harmonyMod != null && harmonyTarget != null)
                {
                    ApplyBlame(
                        error,
                        harmonyMod,
                        BlameConfidence.High,
                        $"Harmony patch on {harmonyTarget.DeclaringType?.Name ?? "?"}.{harmonyTarget.Name} (owner: {harmonyOwner})");
                    return harmonyMod;
                }
            }
        }

        // Tier 3: Heuristics from message and stack trace text (useful for backfilled startup logs).
        var searchText = $"{error.Message}\n{error.StackTrace}";

        // 3a: File path match (most specific RootDir first).
        foreach (var mod in cache.NonOfficialMods)
        {
            if (MatchesModPathText(searchText, mod.RootDir, mod.FolderName))
            {
                ApplyBlame(error, mod, BlameConfidence.Medium, $"File path matches mod folder '{mod.FolderName}'");
                return mod;
            }
        }

        // 3b: Assembly name match in stack trace text.
        if (!string.IsNullOrEmpty(error.StackTrace))
        {
            foreach (var kvp in cache.ByAssemblyName)
            {
                var asmName = kvp.Key;
                var mod = kvp.Value;
                if (IsIgnoredMod(mod))
                {
                    continue;
                }

                if (TraceReferencesAssembly(error.StackTrace, asmName))
                {
                    ApplyBlame(error, mod, BlameConfidence.Medium, $"Stack trace text references assembly '{asmName}'");
                    return mod;
                }
            }
        }

        // 3c: PackageId or [ModName] mention in message text.
        foreach (var mod in cache.NonOfficialMods)
        {
            var pkg = mod.PackageIdPlayerFacing;
            if (!string.IsNullOrEmpty(pkg) && pkg.Length >= 5 && error.Message.ContainsIgnoreCase(pkg))
            {
                ApplyBlame(error, mod, BlameConfidence.Medium, $"Message mentions PackageId '{pkg}'");
                return mod;
            }

            if (!string.IsNullOrEmpty(mod.Name) && mod.Name.Length >= 4 && error.Message.ContainsIgnoreCase($"[{mod.Name}]"))
            {
                ApplyBlame(error, mod, BlameConfidence.Medium, $"Message contains mod tag '[{mod.Name}]'");
                return mod;
            }
        }

        // 3d: DefName lookup from message.
        foreach (var defName in ExtractDefNames(error.Message))
        {
            if (cache.ByDefName.TryGetValue(defName, out var defMod) && !IsIgnoredMod(defMod))
            {
                ApplyBlame(error, defMod, BlameConfidence.Medium, $"Owns Def '{defName}'");
                return defMod;
            }
        }

        // Tier 4: Fallback.
        if (searchText.ContainsOrdinal("Verse.") || searchText.ContainsOrdinal("RimWorld."))
        {
            var coreMod = FindModByPackageId(CorePackageId);
            error.BlamedPackageId = CorePackageId;
            error.BlamedModName = "Core / Unattributed";
            error.BlamedModRootDir = coreMod?.RootDir ?? string.Empty;
            error.BlamedModLoadOrder = coreMod?.loadOrder ?? -1;
            error.Confidence = BlameConfidence.Low;
            error.BlameReason = "Only vanilla/core frames detected; may be a vanilla bug or an indirect mod side-effect.";
            return coreMod;
        }

        error.BlamedPackageId = "unknown";
        error.BlamedModName = "Unknown";
        error.BlamedModRootDir = string.Empty;
        error.BlamedModLoadOrder = -1;
        error.Confidence = BlameConfidence.Unknown;
        error.BlameReason = "No matching mod assembly, Harmony patch, path, or Def found.";
        return null;
    }

    private static void ApplyBlame(CapturedError error, ModContentPack mod, BlameConfidence confidence, string reason)
    {
        error.BlamedPackageId = mod.PackageIdPlayerFacing;
        error.BlamedModName = mod.Name;
        error.BlamedModRootDir = mod.RootDir ?? string.Empty;
        error.BlamedModLoadOrder = mod.loadOrder;
        error.Confidence = confidence;
        error.BlameReason = reason;
    }

    private static CacheSnapshot GetCache()
    {
        lock (CacheSync)
        {
            if (_cache != null && _cache.ByPackageId.Count > 0)
            {
                return _cache;
            }
        }

        var built = BuildSnapshot();
        lock (CacheSync)
        {
            _cache = built;
            return _cache;
        }
    }

    private static CacheSnapshot BuildSnapshot()
    {
        var snapshot = new CacheSnapshot();

        List<ModContentPack>? mods;
        try
        {
            mods = LoadedModManager.RunningModsListForReading?.ToList();
        }
        catch
        {
            return snapshot;
        }

        if (mods == null || mods.Count == 0)
        {
            return snapshot;
        }

        foreach (var mod in mods)
        {
            if (mod == null)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(mod.PackageId))
            {
                snapshot.ByPackageId[mod.PackageId] = mod;
            }

            if (!string.IsNullOrWhiteSpace(mod.PackageIdPlayerFacing))
            {
                snapshot.ByPackageId[mod.PackageIdPlayerFacing] = mod;
            }

            if (!mod.IsOfficialMod && !IsSelf(mod))
            {
                snapshot.NonOfficialMods.Add(mod);
            }

            try
            {
                var loadedAssemblies = mod.assemblies?.loadedAssemblies;
                if (loadedAssemblies != null)
                {
                    foreach (var asm in loadedAssemblies)
                    {
                        if (asm == null || asm == SelfAssembly)
                        {
                            continue;
                        }

                        if (!mod.IsOfficialMod)
                        {
                            snapshot.ByAssembly[asm] = mod;
                            var asmName = asm.GetName().Name;
                            if (!string.IsNullOrWhiteSpace(asmName) && !snapshot.ByAssemblyName.ContainsKey(asmName))
                            {
                                snapshot.ByAssemblyName[asmName] = mod;
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore mods with unreadable assembly lists during early load.
            }

            try
            {
                var defs = mod.AllDefs;
                if (defs != null)
                {
                    foreach (var def in defs)
                    {
                        if (def == null || string.IsNullOrWhiteSpace(def.defName))
                        {
                            continue;
                        }

                        if (!snapshot.ByDefName.TryGetValue(def.defName, out var existing) ||
                            (existing.IsOfficialMod && !mod.IsOfficialMod))
                        {
                            snapshot.ByDefName[def.defName] = mod;
                        }
                    }
                }
            }
            catch
            {
                // Defs may not be populated yet during early constructor phase.
            }
        }

        snapshot.NonOfficialMods.Sort((a, b) => (b.RootDir?.Length ?? 0).CompareTo(a.RootDir?.Length ?? 0));
        return snapshot;
    }

    private static IEnumerable<Patch> EnumeratePatches(Patches info)
    {
        if (info.Prefixes != null) foreach (var p in info.Prefixes) yield return p;
        if (info.Postfixes != null) foreach (var p in info.Postfixes) yield return p;
        if (info.Transpilers != null) foreach (var p in info.Transpilers) yield return p;
        if (info.Finalizers != null) foreach (var p in info.Finalizers) yield return p;
#if RW17
        if (info.InnerPrefixes != null) foreach (var p in info.InnerPrefixes) yield return p;
        if (info.InnerPostfixes != null) foreach (var p in info.InnerPostfixes) yield return p;
        if (info.InnerFinalizers != null) foreach (var p in info.InnerFinalizers) yield return p;
#endif
    }

    internal static (string PackageId, string ModName) ResolvePatchOwner(Patch patch)
    {
        var cache = GetCache();
        var mod = ResolvePatchMod(patch, cache);
        if (mod != null)
        {
            return (mod.PackageIdPlayerFacing, mod.Name);
        }

        var fallback = string.IsNullOrWhiteSpace(patch.owner) ? "unknown" : patch.owner;
        return (fallback, fallback);
    }

    private static ModContentPack? ResolvePatchMod(Patch patch, CacheSnapshot cache)
    {
        try
        {
            var patchAsm = patch.PatchMethod?.DeclaringType?.Assembly;
            if (patchAsm != null && patchAsm != SelfAssembly && cache.ByAssembly.TryGetValue(patchAsm, out var asmMod))
            {
                return asmMod;
            }
        }
        catch
        {
            // Fall through to owner lookup.
        }

        if (!string.IsNullOrWhiteSpace(patch.owner) && cache.ByPackageId.TryGetValue(patch.owner, out var ownerMod))
        {
            return ownerMod;
        }

        return null;
    }

    private static bool IsSelf(ModContentPack mod) =>
        string.Equals(mod.PackageId, SelfPackageId, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mod.PackageIdPlayerFacing, SelfPackageId, StringComparison.OrdinalIgnoreCase);

    private static bool IsIgnoredMod(ModContentPack mod) =>
        mod.IsOfficialMod || IsSelf(mod);
}
