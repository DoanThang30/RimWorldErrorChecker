using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimErrorChecker.Models;

namespace RimErrorChecker.Core;

public static class ReportBuilder
{
    internal static bool IsFallbackBucket(string? packageId) =>
        string.Equals(packageId, "Ludeon.RimWorld", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(packageId, "unknown", StringComparison.OrdinalIgnoreCase);

    internal static int FallbackSortOrder(string? packageId)
    {
        if (string.Equals(packageId, "Ludeon.RimWorld", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (string.Equals(packageId, "unknown", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        return 0;
    }

    public static string FormatSourceLine(CapturedError entry)
    {
        if (!string.IsNullOrEmpty(entry.SourceFile) && !string.IsNullOrEmpty(entry.SourceXPath))
        {
            return $"XML Source: {entry.SourceFile}  |  XPath: {entry.SourceXPath}";
        }

        if (!string.IsNullOrEmpty(entry.SourceFile))
        {
            return $"XML Source: {entry.SourceFile}";
        }

        return $"XPath: {entry.SourceXPath}";
    }

    public static string BuildErrorReport(IReadOnlyList<CapturedError> items, int droppedUniqueCount = 0, long? nowUtcTicks = null)
    {
        var nowTicks = nowUtcTicks ?? DateTime.UtcNow.Ticks;
        var errorCount = 0;
        var warnCount = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Severity == ErrorSeverity.Error)
            {
                errorCount++;
            }
            else if (items[i].Severity == ErrorSeverity.Warning)
            {
                warnCount++;
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine("# RimErrorChecker Report");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Total unique entries: {items.Count} ({errorCount} errors, {warnCount} warnings)");
        if (droppedUniqueCount > 0)
        {
            sb.AppendLine($"Note: {droppedUniqueCount} additional unique entries were dropped after reaching the {ErrorStore.MaxUniqueEntries}-entry cap.");
        }

        sb.AppendLine();

        var rootCauseBullets = BuildRootCauseBullets(items, nowTicks);
        if (rootCauseBullets.Count > 0)
        {
            sb.AppendLine("## Likely Root Causes");
            sb.AppendLine();
            for (var i = 0; i < rootCauseBullets.Count; i++)
            {
                sb.AppendLine($"- {rootCauseBullets[i]}");
            }

            sb.AppendLine();
        }

        var grouped = items
            .GroupBy(e => e.BlamedPackageId, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => FallbackSortOrder(g.Key))
            .ThenByDescending(g => g.Count(e => e.Severity == ErrorSeverity.Error))
            .ThenByDescending(g => g.Count())
            .ThenBy(g => g.First().BlamedModName, StringComparer.OrdinalIgnoreCase);

        var traceIds = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var group in grouped)
        {
            var sample = group.First();
            sb.AppendLine($"## {sample.BlamedModName} (`{sample.BlamedPackageId}`)");
            sb.AppendLine();

            foreach (var entry in group.OrderByDescending(e => e.Severity == ErrorSeverity.Error).ThenByDescending(e => e.Count))
            {
                AppendEntry(sb, entry, nowTicks, traceIds);
            }
        }

        return sb.ToString();
    }

    public static string BuildSingleErrorReport(CapturedError entry, long nowUtcTicks)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"### {entry.BlamedModName} (`{entry.BlamedPackageId}`)");
        AppendEntry(sb, entry, nowUtcTicks, traceIds: null);
        return sb.ToString();
    }

    public static string BuildConflictsReport(IReadOnlyList<HarmonyConflictInfo> conflicts)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# RimErrorChecker Harmony Conflicts Report");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Total multi-mod patched methods: {conflicts.Count}");
        sb.AppendLine();

        for (var i = 0; i < conflicts.Count; i++)
        {
            AppendConflict(sb, conflicts[i]);
        }

        return sb.ToString();
    }

    public static void AppendConflict(StringBuilder sb, HarmonyConflictInfo conflict)
    {
        sb.AppendLine($"- **[{conflict.Risk.ToString().ToUpperInvariant()}]** `{conflict.TargetMethod}` ({conflict.DistinctModIds.Count} mods)");
        foreach (var p in conflict.Patches)
        {
            sb.AppendLine($"  - `[{p.PatchKind}]` {p.ModName} (`{p.PackageId}`) — `{p.PatchMethodName}` (priority `{p.Priority}`)");
        }

        sb.AppendLine();
    }

    private static List<string> BuildRootCauseBullets(IReadOnlyList<CapturedError> items, long nowTicks)
    {
        var bullets = new List<string>();
        var fatalAborts = new List<string>();
        var fatalAbortSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missingTypesByMod = new Dictionary<string, (HashSet<string> Types, List<string> SampleTypes, int Unique, int Hits)>(StringComparer.OrdinalIgnoreCase);
        var binaryMismatches = new Dictionary<string, (int Unique, int Hits)>(StringComparer.OrdinalIgnoreCase);
        var duplicateDefs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var activeSpam = new List<(CapturedError Entry, float Rate)>();
        var cascadingUnique = 0;
        var cascadingHits = 0;

        for (var i = 0; i < items.Count; i++)
        {
            var e = items[i];
            var msg = e.Message ?? string.Empty;
            var combined = string.IsNullOrEmpty(e.StackTrace) ? msg : $"{msg}\n{e.StackTrace}";
            var affected = Math.Max(1, e.UniqueVariantCount);

            if (msg.ContainsIgnoreCase("Caught exception while loading play data") &&
                msg.ContainsIgnoreCase("Resetting mods config"))
            {
                var pkg = string.IsNullOrWhiteSpace(e.BlamedPackageId) ? "unknown" : e.BlamedPackageId;
                if (fatalAbortSet.Add(pkg))
                {
                    fatalAborts.Add(pkg);
                }
            }

            var missingType = ModAttribution.ExtractMissingTypeName(msg);
            if (!string.IsNullOrEmpty(missingType))
            {
                var pkgKey = string.IsNullOrWhiteSpace(e.BlamedPackageId) ? "unknown" : e.BlamedPackageId;
                if (missingTypesByMod.TryGetValue(pkgKey, out var cur))
                {
                    if (cur.Types.Add(missingType!) && cur.SampleTypes.Count < 5)
                    {
                        cur.SampleTypes.Add(missingType!);
                    }

                    missingTypesByMod[pkgKey] = (cur.Types, cur.SampleTypes, cur.Unique + affected, cur.Hits + e.Count);
                }
                else
                {
                    var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { missingType! };
                    var samples = new List<string> { missingType! };
                    missingTypesByMod[pkgKey] = (types, samples, affected, e.Count);
                }
            }

            if (combined.ContainsIgnoreCase("MissingMethodException") ||
                combined.ContainsIgnoreCase("MissingFieldException") ||
                combined.ContainsIgnoreCase("TypeLoadException") ||
                combined.ContainsIgnoreCase("BadImageFormatException"))
            {
                if (binaryMismatches.TryGetValue(e.BlamedPackageId, out var cur))
                {
                    binaryMismatches[e.BlamedPackageId] = (cur.Unique + affected, cur.Hits + e.Count);
                }
                else
                {
                    binaryMismatches[e.BlamedPackageId] = (affected, e.Count);
                }
            }

            if (msg.ContainsIgnoreCase("has multiple ") ||
                msg.ContainsIgnoreCase("Duplicate defName") ||
                msg.ContainsIgnoreCase("Duplicate XML node") ||
                msg.ContainsIgnoreCase("Adding duplicate "))
            {
                duplicateDefs[e.BlamedPackageId] = duplicateDefs.TryGetValue(e.BlamedPackageId, out var c) ? c + affected : affected;
            }

            var rate = e.GetActiveRate(nowTicks);
            if (rate >= CapturedError.ActiveSpamThreshold)
            {
                activeSpam.Add((e, rate));
            }

            if (msg.ContainsIgnoreCase("Could not resolve cross-reference") ||
                msg.ContainsIgnoreCase(": no race") ||
                msg.ContainsIgnoreCase("has no race") ||
                msg.ContainsIgnoreCase("Could not load Texture2D") ||
                msg.ContainsIgnoreCase("Failed to find any textures") ||
                msg.ContainsIgnoreCase("Collection cannot init: No textures") ||
                msg.ContainsIgnoreCase("MatFrom with null sourceTex"))
            {
                cascadingUnique += affected;
                cascadingHits += e.Count;
            }
        }

        for (var i = 0; i < fatalAborts.Count; i++)
        {
            var pkg = fatalAborts[i];
            bullets.Add(
                $"**Fatal load abort** in `{pkg}` — PlayDataLoader threw an exception and reset ModsConfig mid-load. Most downstream texture, cross-reference, and DefaultStuffFor errors are cascading symptoms.");
        }

        foreach (var kvp in missingTypesByMod.OrderByDescending(k => k.Value.Unique).ThenByDescending(k => k.Value.Hits))
        {
            if (kvp.Value.Types.Count == 1)
            {
                bullets.Add(
                    $"**Missing C# type** `{kvp.Value.SampleTypes[0]}` (blamed: `{kvp.Key}`) — broke **{kvp.Value.Unique}** Def load entries (**{kvp.Value.Hits}** total hits). This commonly causes cascading cross-reference and 'no race' errors.");
            }
            else
            {
                var sampleList = string.Join(", ", kvp.Value.SampleTypes.Select(t => $"`{t}`"));
                var remaining = kvp.Value.Types.Count - kvp.Value.SampleTypes.Count;
                if (remaining > 0)
                {
                    sampleList += $" (+{remaining} more)";
                }

                bullets.Add(
                    $"**Missing C# types** in `{kvp.Key}` ({kvp.Value.Types.Count} types, e.g. {sampleList}) — broke **{kvp.Value.Unique}** Def load entries (**{kvp.Value.Hits}** total hits). Likely missing or failed DLL for this RimWorld version.");
            }
        }

        foreach (var kvp in binaryMismatches.OrderByDescending(k => k.Value.Unique).ThenByDescending(k => k.Value.Hits))
        {
            bullets.Add(
                $"**Binary / API mismatch** in `{kvp.Key}` — **{kvp.Value.Unique}** entries (**{kvp.Value.Hits}** total hits). Likely outdated for this RimWorld version.");
        }

        foreach (var kvp in duplicateDefs.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            bullets.Add($"**Duplicate Defs** in `{kvp.Key}` — **{kvp.Value}** duplicate Def entries.");
        }

        foreach (var spam in activeSpam.OrderByDescending(s => s.Rate))
        {
            var msg = spam.Entry.Message ?? string.Empty;
            var firstLineIdx = msg.IndexOfAny(new[] { '\r', '\n' });
            if (firstLineIdx >= 0)
            {
                msg = msg.Substring(0, firstLineIdx);
            }

            if (msg.Length > 100)
            {
                msg = msg.Substring(0, 100) + "...";
            }

            bullets.Add($"**Active spam** in `{spam.Entry.BlamedPackageId}` ({(int)Math.Round(spam.Rate)}/s) — {msg}");
        }

        if (cascadingUnique > 0)
        {
            bullets.Add(
                $"**Cascading secondary symptoms**: **{cascadingUnique}** cross-reference / missing-race / missing-texture entries (**{cascadingHits}** total hits). Fixing the Def-loading errors above usually resolves most of these.");
        }

        return bullets;
    }

    private static void AppendEntry(
        StringBuilder sb,
        CapturedError entry,
        long nowTicks,
        Dictionary<string, string>? traceIds)
    {
        var sev = entry.Severity == ErrorSeverity.Error ? "ERROR" : "WARN";
        var activeRate = entry.GetActiveRate(nowTicks);
        var rateNote = activeRate >= CapturedError.ActiveSpamThreshold
            ? $" [SPAM {(int)Math.Round(activeRate)}/s]"
            : (entry.PeakHitsPerSecond >= CapturedError.ActiveSpamThreshold
                ? $" [peak {(int)Math.Round(entry.PeakHitsPerSecond)}/s]"
                : string.Empty);

        sb.AppendLine($"- **[{sev}]** (x{entry.Count}){rateNote} — {entry.Message}");
        sb.AppendLine($"  - Blame (`{entry.Confidence}`): {entry.BlameReason}");

        var variantsLine = entry.FormatVariantsLine();
        if (!string.IsNullOrEmpty(variantsLine))
        {
            sb.AppendLine($"  - {variantsLine}");
        }

        if (!string.IsNullOrEmpty(entry.SourceFile) || !string.IsNullOrEmpty(entry.SourceXPath))
        {
            sb.AppendLine($"  - {FormatSourceLine(entry)}");
        }

        if (entry.ConflictingHarmonyMods.Count >= 2)
        {
            sb.AppendLine($"  - Harmony conflict candidates: {string.Join(", ", entry.ConflictingHarmonyMods)}");
        }

        if (entry.SuggestedFixes.Count > 0)
        {
            sb.AppendLine("  - Potential fixes:");
            foreach (var fix in entry.SuggestedFixes)
            {
                sb.AppendLine($"    - {fix}");
            }
        }

        if (!string.IsNullOrWhiteSpace(entry.StackTrace))
        {
            var trimmedTrace = entry.StackTrace.Trim();
            if (traceIds != null)
            {
                if (traceIds.TryGetValue(trimmedTrace, out var existingId))
                {
                    sb.AppendLine($"  - Stack trace: same as `{existingId}`");
                }
                else
                {
                    var id = $"Trace #{traceIds.Count + 1}";
                    traceIds[trimmedTrace] = id;
                    sb.AppendLine($"  - Stack trace (`{id}`):");
                    sb.AppendLine("    ```");
                    sb.AppendLine(trimmedTrace);
                    sb.AppendLine("    ```");
                }
            }
            else
            {
                sb.AppendLine("  - Stack trace:");
                sb.AppendLine("    ```");
                sb.AppendLine(trimmedTrace);
                sb.AppendLine("    ```");
            }
        }

        sb.AppendLine();
    }
}
