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
        new(@"Duplicate defName[^:\r\n]*:\s*([A-Za-z0-9_\-]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase),
        new(@"resolving references for def\s+([A-Za-z0-9_\-]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase)
    };

    private static readonly Regex ExplicitModPackageIdRegex =
        new(@"^Mod\s+([A-Za-z0-9_.\-]+)\s+has\s+multiple\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex MissingTypeRegex =
        new(@"Could not find (?:a )?(?:type|class)(?: named)?\s+([A-Za-z_][A-Za-z0-9_.+]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex LoadingProgressContentRegex =
        new(@"^\[Loading Progress\][^\r\n]*working on content from '([^']+)' \(([^)]+)\)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly string[] InfrastructureTypePrefixes =
    {
        "Verse.Log",
        "Verse.PlayDataLoader",
        "Verse.LoadedModManager",
        "Verse.DirectXmlToObjectNew",
        "Verse.DirectXmlLoader",
        "Verse.DirectXmlCrossRefLoader",
        "Verse.DefDatabase",
        "Verse.LongEventHandler",
        "Verse.Root",
        "Verse.GenThreading",
        "Verse.GenGeneric",
        "Verse.ParseHelper",
        "RimWorld.DefGenerator"
    };

    private static readonly string[] HarmonyFooterPrefixes =
    {
        "- PREFIX ",
        "- POSTFIX ",
        "- TRANSPILER ",
        "- FINALIZER ",
        "- INNERPREFIX ",
        "- INNERPOSTFIX ",
        "- INNERFINALIZER "
    };

    private static readonly HashSet<string> BuiltInNamespaces = new(StringComparer.OrdinalIgnoreCase)
    {
        "Verse", "RimWorld", "System", "UnityEngine", "HarmonyLib", "LudeonTK"
    };

    private static readonly HashSet<string> GenericTypeTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "RimWorld", "Vanilla", "Expanded", "Framework", "Library", "Patch", "Patches",
        "Comps", "CoreLib", "Tools", "Utils", "Common", "Shared", "Assets", "Models",
        "Harmony", "Verse", "System", "Unity"
    };

    private static CacheSnapshot? _cache;

    private sealed class CacheSnapshot
    {
        private readonly object _nsSync = new();
        private Dictionary<string, ModContentPack>? _byRootNamespace;

        public Dictionary<Assembly, ModContentPack> ByAssembly { get; } = new();
        public Dictionary<string, ModContentPack> ByAssemblyName { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ModContentPack> ByPackageId { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ModContentPack> ByDefName { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<ModContentPack> NonOfficialMods { get; } = new();

        public Dictionary<string, ModContentPack> GetOrBuildRootNamespaces()
        {
            if (_byRootNamespace != null)
            {
                return _byRootNamespace;
            }

            lock (_nsSync)
            {
                if (_byRootNamespace != null)
                {
                    return _byRootNamespace;
                }

                var map = new Dictionary<string, ModContentPack>(StringComparer.OrdinalIgnoreCase);
                foreach (var kvp in ByAssembly)
                {
                    var asm = kvp.Key;
                    var mod = kvp.Value;
                    var asmName = asm.GetName().Name;
                    if (!string.IsNullOrWhiteSpace(asmName) &&
                        asmName!.Length >= 4 &&
                        !BuiltInNamespaces.Contains(asmName) &&
                        !map.ContainsKey(asmName))
                    {
                        map[asmName] = mod;
                    }

                    IndexAssemblyRootNamespaces(asm, mod, map);
                }

                _byRootNamespace = map;
                return map;
            }
        }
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

    internal static bool IsInfrastructureMethod(string? declaringTypeFullName)
    {
        if (string.IsNullOrWhiteSpace(declaringTypeFullName))
        {
            return true;
        }

        var typeName = declaringTypeFullName!;
        if (typeName.StartsWith("System.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        for (var i = 0; i < InfrastructureTypePrefixes.Length; i++)
        {
            var prefix = InfrastructureTypePrefixes[i];
            if (string.Equals(typeName, prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (typeName.Length > prefix.Length &&
                typeName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var sep = typeName[prefix.Length];
                if (sep == '+' || sep == '`' || sep == '.')
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static string? ExtractExplicitModPackageId(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        var match = ExplicitModPackageIdRegex.Match(message!);
        return match.Success && match.Groups.Count >= 2 ? match.Groups[1].Value : null;
    }

    internal static string? ExtractMissingTypeName(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        if (message!.ContainsIgnoreCase("Trying to use ") && message.ContainsIgnoreCase(" instead"))
        {
            return null;
        }

        var match = MissingTypeRegex.Match(message);
        return match.Success && match.Groups.Count >= 2 ? match.Groups[1].Value : null;
    }

    internal static string? ExtractLoadingProgressContentPackageId(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        var match = LoadingProgressContentRegex.Match(message!);
        return match.Success && match.Groups.Count >= 3 ? match.Groups[2].Value.Trim() : null;
    }

    internal static string StripHarmonyPatchFooter(string? stackTrace)
    {
        if (string.IsNullOrEmpty(stackTrace))
        {
            return string.Empty;
        }

        var lines = stackTrace!.Split('\n');
        var kept = new List<string>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].TrimStart();
            var isFooter = false;
            for (var p = 0; p < HarmonyFooterPrefixes.Length; p++)
            {
                if (trimmed.StartsWith(HarmonyFooterPrefixes[p], StringComparison.OrdinalIgnoreCase))
                {
                    isFooter = true;
                    break;
                }
            }

            if (!isFooter)
            {
                kept.Add(lines[i]);
            }
        }

        return string.Join("\n", kept);
    }

    internal static string ExtractEmbeddedStackTrace(string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return string.Empty;
        }

        var firstNewline = message!.IndexOf('\n');
        if (firstNewline < 0)
        {
            return string.Empty;
        }

        var body = StripHarmonyPatchFooter(message.Substring(firstNewline + 1));
        if (string.IsNullOrEmpty(body))
        {
            return string.Empty;
        }

        var lines = body.Split('\n');
        var frames = new List<string>();
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith("at ", StringComparison.OrdinalIgnoreCase))
            {
                frames.Add(trimmed);
            }
        }

        return frames.Count > 0 ? string.Join("\n", frames) : string.Empty;
    }

    internal static string? ExtractRootNamespace(string? fullTypeName)
    {
        if (string.IsNullOrWhiteSpace(fullTypeName))
        {
            return null;
        }

        var text = fullTypeName!.Trim();
        var plusIdx = text.IndexOf('+');
        if (plusIdx >= 0)
        {
            text = text.Substring(0, plusIdx);
        }

        var dotIdx = text.IndexOf('.');
        var root = dotIdx >= 0 ? text.Substring(0, dotIdx) : text;
        if (root.Length < 3 || BuiltInNamespaces.Contains(root))
        {
            return null;
        }

        return root;
    }

    internal static List<string> ExtractMeaningfulTypeTokens(string? rootNamespace)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(rootNamespace))
        {
            return results;
        }

        var parts = rootNamespace!.Split(new[] { '_', '-', '.' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (part.Length >= 5 &&
                !GenericTypeTokens.Contains(part) &&
                !results.Contains(part, StringComparer.OrdinalIgnoreCase))
            {
                results.Add(part);
            }
        }

        return results;
    }

    internal static bool TraceReferencesAssembly(string? stackTrace, string? assemblyName)
    {
        if (string.IsNullOrEmpty(stackTrace) || string.IsNullOrEmpty(assemblyName) || assemblyName!.Length < 3)
        {
            return false;
        }

        var trace = StripHarmonyPatchFooter(stackTrace);
        return !string.IsNullOrEmpty(trace) && TextReferencesAssembly(trace, assemblyName);
    }

    internal static string? FindFirstReferencedAssembly(
        string? stackTrace,
        IEnumerable<string> assemblyNames,
        Func<string, bool>? isAllowed = null)
    {
        var trace = StripHarmonyPatchFooter(stackTrace);
        if (string.IsNullOrEmpty(trace))
        {
            return null;
        }

        var candidates = new List<string>();
        foreach (var name in assemblyNames)
        {
            if (!string.IsNullOrEmpty(name) && name.Length >= 3 && (isAllowed == null || isAllowed(name)))
            {
                candidates.Add(name);
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        var lines = trace.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            for (var j = 0; j < candidates.Count; j++)
            {
                if (TextReferencesAssembly(line, candidates[j]))
                {
                    return candidates[j];
                }
            }
        }

        return null;
    }

    private static bool TextReferencesAssembly(string trace, string asm)
    {
        // Pattern A: <assemblyName>. with non-identifier, non-dot boundary before it.
        var dotToken = asm + ".";
        var idx = 0;
        while ((idx = trace.IndexOf(dotToken, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            if (idx == 0 || !IsIdentOrDot(trace[idx - 1]))
            {
                return true;
            }

            idx += dotToken.Length;
        }

        // Pattern B: "in <assemblyName>" with word boundaries (avoids "in System.Private.CoreLib.dll").
        var inToken = "in " + asm;
        idx = 0;
        while ((idx = trace.IndexOf(inToken, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var leftOk = idx == 0 || !char.IsLetterOrDigit(trace[idx - 1]);
            var afterIdx = idx + inToken.Length;
            var rightOk = afterIdx == trace.Length || !(char.IsLetterOrDigit(trace[afterIdx]) || trace[afterIdx] == '_');
            if (leftOk && rightOk)
            {
                return true;
            }

            idx += inToken.Length;
        }

        // Pattern C: dynamic XML serializer frames (e.g. ParseAndSetListField_AriandelLibrary_AnimFw_Core_AnimFacingKey).
        return trace.ContainsIgnoreCase($"Field_{asm}_") || trace.ContainsIgnoreCase($"Def_{asm}_");
    }

    private static bool IsIdentOrDot(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.';

    public static ModContentPack? Attribute(CapturedError error, StackTrace? liveTrace, ModContentPack? xmlMod = null)
    {
        var cache = GetCache();
        ModContentPack? blamedMod = null;
        var conflictingOwners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Pre-Tier 0: Explicit packageId stated directly by RimWorld (e.g. "Mod <pkg> has multiple ...").
        var explicitPkg = ExtractExplicitModPackageId(error.Message);
        if (explicitPkg != null &&
            cache.ByPackageId.TryGetValue(explicitPkg, out var explicitMod) &&
            !IsIgnoredMod(explicitMod))
        {
            ApplyBlame(
                error,
                explicitMod,
                BlameConfidence.High,
                $"Message explicitly names mod '{explicitMod.PackageIdPlayerFacing}'");
            return explicitMod;
        }

        // Pre-Tier 0: Loading Progress deferred action naming the content owner.
        var lpPkg = ExtractLoadingProgressContentPackageId(error.Message);
        if (lpPkg != null)
        {
            if (lpPkg.StartsWith("Ludeon.RimWorld", StringComparison.OrdinalIgnoreCase))
            {
                var coreMod = FindModByPackageId(CorePackageId);
                error.BlamedPackageId = CorePackageId;
                error.BlamedModName = "Core / Unattributed";
                error.BlamedModRootDir = coreMod?.RootDir ?? string.Empty;
                error.BlamedModLoadOrder = coreMod?.loadOrder ?? -1;
                error.Confidence = BlameConfidence.Low;
                error.BlameReason = $"Loading Progress deferred action on official content '{lpPkg}'";
                return coreMod;
            }

            if (cache.ByPackageId.TryGetValue(lpPkg, out var lpMod) && !IsIgnoredMod(lpMod))
            {
                ApplyBlame(
                    error,
                    lpMod,
                    BlameConfidence.Medium,
                    $"Loading Progress deferred action on content from '{lpMod.PackageIdPlayerFacing}'");
                return lpMod;
            }
        }

        // Pre-Tier 0: Missing C# type during Def load (not inside a PatchOperation directly blaming the patcher).
        if (string.IsNullOrEmpty(error.SourceXPath))
        {
            var missingType = ExtractMissingTypeName(error.Message);
            if (missingType != null)
            {
                var typeMod = FindModByMissingType(missingType, cache, out var matchedHint);
                if (typeMod != null && !IsIgnoredMod(typeMod))
                {
                    ApplyBlame(
                        error,
                        typeMod,
                        BlameConfidence.High,
                        $"Missing type '{missingType}' matches mod '{typeMod.PackageIdPlayerFacing}' ({matchedHint})");
                    return typeMod;
                }
            }
        }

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

                    // Tier 2: Check Harmony patches on the original method (and record multi-mod conflicts),
                    // skipping logging/loading infrastructure frames that wrap unrelated mod errors.
                    MethodBase? origMethod = null;
                    Patches? patchInfo = null;
                    try
                    {
                        origMethod = Harmony.GetOriginalMethodFromStackframe(frame) ?? frameMethod;
                        if (origMethod == null || IsInfrastructureMethod(origMethod.DeclaringType?.FullName))
                        {
                            continue;
                        }

                        patchInfo = Harmony.GetPatchInfo(origMethod);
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

        // 3b: Assembly name match in frame order (embedded exception trace first, then outer trace minus Harmony footers).
        var isLoadingProgressMsg = error.Message != null &&
                                   error.Message.StartsWith("[Loading Progress]", StringComparison.OrdinalIgnoreCase);

        bool IsAllowedTraceAssembly(string asmName)
        {
            var candidate = cache.ByAssemblyName[asmName];
            if (IsIgnoredMod(candidate))
            {
                return false;
            }

            return !isLoadingProgressMsg ||
                   !string.Equals(candidate.PackageIdPlayerFacing, "ilyvion.LoadingProgress", StringComparison.OrdinalIgnoreCase);
        }

        var embeddedAsm = FindFirstReferencedAssembly(
            ExtractEmbeddedStackTrace(error.Message),
            cache.ByAssemblyName.Keys,
            IsAllowedTraceAssembly);
        if (embeddedAsm != null)
        {
            var embeddedMod = cache.ByAssemblyName[embeddedAsm];
            ApplyBlame(error, embeddedMod, BlameConfidence.Medium, $"Embedded exception stack trace references assembly '{embeddedAsm}'");
            return embeddedMod;
        }

        var traceAsm = FindFirstReferencedAssembly(
            error.StackTrace,
            cache.ByAssemblyName.Keys,
            IsAllowedTraceAssembly);
        if (traceAsm != null)
        {
            var traceMod = cache.ByAssemblyName[traceAsm];
            ApplyBlame(error, traceMod, BlameConfidence.Medium, $"Stack trace text references assembly '{traceAsm}'");
            return traceMod;
        }

        // 3c: PackageId or [ModName] mention in the first line of the message text.
        var firstLine = error.Message ?? string.Empty;
        var firstLineEnd = firstLine.IndexOfAny(new[] { '\r', '\n' });
        if (firstLineEnd >= 0)
        {
            firstLine = firstLine.Substring(0, firstLineEnd);
        }

        foreach (var mod in cache.NonOfficialMods)
        {
            var pkg = mod.PackageIdPlayerFacing;
            if (isLoadingProgressMsg &&
                string.Equals(pkg, "ilyvion.LoadingProgress", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(pkg) && pkg.Length >= 5 && firstLine.ContainsIgnoreCase(pkg))
            {
                ApplyBlame(error, mod, BlameConfidence.Medium, $"Message mentions PackageId '{pkg}'");
                return mod;
            }

            if (!string.IsNullOrEmpty(mod.Name) && mod.Name.Length >= 4 && firstLine.ContainsIgnoreCase($"[{mod.Name}]"))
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

        // 3e: Missing C# type fallback (e.g., when SourceXPath was set or backfilled).
        var fallbackMissingType = ExtractMissingTypeName(error.Message);
        if (fallbackMissingType != null)
        {
            var typeMod = FindModByMissingType(fallbackMissingType, cache, out var matchedHint);
            if (typeMod != null && !IsIgnoredMod(typeMod))
            {
                ApplyBlame(error, typeMod, BlameConfidence.Medium, $"Missing type '{fallbackMissingType}' matches mod '{typeMod.PackageIdPlayerFacing}' ({matchedHint})");
                return typeMod;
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

    private static void IndexAssemblyRootNamespaces(Assembly asm, ModContentPack mod, Dictionary<string, ModContentPack> byRootNamespace)
    {
        Type?[]? types = null;
        try
        {
            types = asm.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types;
        }
        catch
        {
            return;
        }

        if (types == null)
        {
            return;
        }

        for (var i = 0; i < types.Length; i++)
        {
            var type = types[i];
            if (type == null)
            {
                continue;
            }

            var rootNs = ExtractRootNamespace(type.Namespace);
            if (rootNs != null && !byRootNamespace.ContainsKey(rootNs))
            {
                byRootNamespace[rootNs] = mod;
            }
        }
    }

    private static ModContentPack? FindModByMissingType(string missingType, CacheSnapshot cache, out string matchedHint)
    {
        matchedHint = string.Empty;
        var rootNs = ExtractRootNamespace(missingType);
        if (rootNs == null)
        {
            return null;
        }

        if (cache.ByAssemblyName.TryGetValue(rootNs, out var asmMod) && !IsIgnoredMod(asmMod))
        {
            matchedHint = $"assembly '{rootNs}'";
            return asmMod;
        }

        if (cache.GetOrBuildRootNamespaces().TryGetValue(rootNs, out var nsMod) && !IsIgnoredMod(nsMod))
        {
            matchedHint = $"namespace '{rootNs}'";
            return nsMod;
        }

        // Token fallback for mods whose DLL failed to load (e.g., broken 1.7 assembly).
        var tokens = ExtractMeaningfulTypeTokens(rootNs);
        foreach (var token in tokens)
        {
            ModContentPack? singleMatch = null;
            var matchCount = 0;

            foreach (var mod in cache.NonOfficialMods)
            {
                if (IsIgnoredMod(mod))
                {
                    continue;
                }

                if ((mod.PackageIdPlayerFacing?.ContainsIgnoreCase(token) ?? false) ||
                    (mod.Name?.ContainsIgnoreCase(token) ?? false) ||
                    (mod.FolderName?.ContainsIgnoreCase(token) ?? false))
                {
                    singleMatch = mod;
                    matchCount++;
                    if (matchCount > 1)
                    {
                        break;
                    }
                }
            }

            if (matchCount == 1 && singleMatch != null)
            {
                matchedHint = $"token '{token}'";
                return singleMatch;
            }
        }

        return null;
    }

    private static bool IsSelf(ModContentPack mod) =>
        string.Equals(mod.PackageId, SelfPackageId, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mod.PackageIdPlayerFacing, SelfPackageId, StringComparison.OrdinalIgnoreCase);

    private static bool IsIgnoredMod(ModContentPack mod) =>
        mod.IsOfficialMod || IsSelf(mod);
}
