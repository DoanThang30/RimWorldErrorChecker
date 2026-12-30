using System;
using System.Text.RegularExpressions;

namespace RimErrorChecker.Core;

internal readonly struct NormalizedErrorPattern
{
    public bool IsCollapsed { get; }
    public string GroupKey { get; }
    public string DisplayMessage { get; }
    public string? VariantLabel { get; }
    public string? VariantNoun { get; }

    public NormalizedErrorPattern(
        bool isCollapsed,
        string groupKey,
        string displayMessage,
        string? variantLabel,
        string? variantNoun)
    {
        IsCollapsed = isCollapsed;
        GroupKey = groupKey;
        DisplayMessage = displayMessage;
        VariantLabel = variantLabel;
        VariantNoun = variantNoun;
    }
}

internal static class ErrorPatternNormalizer
{
    private static readonly Regex ExcLoadingDefRegex =
        new(@"^Exception loading def from file ([^:\r\n]+):\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ModHasMultipleRegex =
        new(@"^Mod ([^\s]+) has multiple ([^\s]+) named ([^\s.]+)\. Skipping\.", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CrossRefWanterRegex =
        new(@"^Could not resolve cross-reference to ([^\s]+) named ([^\s]+) \(wanter=([^)]+)\)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CrossRefGiveToRegex =
        new(@"^Could not resolve cross-reference: No ([^\s]+) named ([^\s]+) found to give to ([^\s]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ConfigErrorRegex =
        new(@"^Config error in ([^:\r\n]+):\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ExcConfigErrorsRegex =
        new(@"^Exception in ConfigErrors\(\) of ([^:\r\n]+):\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ErrResolveRefRegex =
        new(@"^Error while resolving references for def ([^:\r\n]+):\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ParsedAsIntRegex =
        new(@"^Parsed ([0-9.,\-]+) as int\.$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex LoadTexture2DRegex =
        new(@"^Could not load Texture2D at '([^']+)' in any active mod or in base resources\.?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex FindAnyTexturesRegex =
        new(@"^Failed to find any textures at (.+?)(?:\s+while constructing\b.*)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CollectionNoTexturesRegex =
        new(@"^Collection cannot init:\s*No textures found at path (.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SerializeDefXmlRegex =
        new(@"^\[SerializeDefXML\]\s+([^\s.]+)\.([^\s]+)\s+keeps the C# default but parent '([^']+)' sets\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex AddingDuplicateDefRegex =
        new(@"^Adding duplicate ([^\s]+) name:\s*([^\s]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ErrorInitModDefRegex =
        new(@"^Error while initializing '([^']+)' from mod '([^']+)':\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex JobDriverPhaseRegex =
        new(@"^Exception in JobDriver ([^:\r\n]+?) for pawn (.+?) driver=([^\s]+)(?:\s+\(toilIndex=(-?\d+)\))?(?:\s+driver\.job=\(([^\s(]+))?", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex JobDriverToilRegex =
        new(@"^JobDriver threw exception in (toil .+?) for pawn (.+?) driver=([^\s]+)(?:\s+\(toilIndex=(-?\d+)\))?(?:\s+driver\.job=\(([^\s(]+))?", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ExcTickingThingRegex =
        new(@"^Exception ticking ([A-Za-z_][A-Za-z0-9_]*?)(\d+)\s+\(at \([^)]+\)\):\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ExcScribeRegex =
        new(@"^Exception while (saving|loading) ([A-Za-z0-9_.]+)\(([^\r\n]+?)\):\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ScribeCoordsRegex =
        new(@"\s+at=\([^)]+\)", RegexOptions.Compiled);

    private static readonly Regex TrailingDigitsRegex =
        new(@"([A-Za-z_][A-Za-z0-9_]*?)\d+\b", RegexOptions.Compiled);

    private static readonly Regex ReleaseDestroyedThingRegex =
        new(@"^Releasing destroyed thing ([A-Za-z_][A-Za-z0-9_]*?)(\d+) for (.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex NotDeepSavedRegex =
        new(@"^Object with load ID ([A-Za-z_][A-Za-z0-9_]*?)(\d+) is referenced \(xml node name: ([^)]+)\) but is not deep-saved\.", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ModSkippedRegex =
        new(@"^(\[[^\]]+\]\s+[A-Za-z0-9_.]+\s+skipped)\s+([^:\r\n]+):\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    internal static NormalizedErrorPattern Normalize(string message)
    {
        var lineEnd = message.IndexOfAny(new[] { '\r', '\n' });
        var firstLine = lineEnd >= 0 ? message.Substring(0, lineEnd) : message;

        Match m;

        m = ExcLoadingDefRegex.Match(firstLine);
        if (m.Success)
        {
            var fileName = m.Groups[1].Value.Trim();
            var detail = m.Groups[2].Value.Trim();
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"ExcLoadDef|{detail}",
                displayMessage: $"Exception loading def: {detail}",
                variantLabel: fileName,
                variantNoun: "files");
        }

        m = ModHasMultipleRegex.Match(firstLine);
        if (m.Success)
        {
            var pkg = m.Groups[1].Value;
            var defType = m.Groups[2].Value;
            var defName = m.Groups[3].Value;
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"ModDupDef|{pkg}|{defType}",
                displayMessage: $"Mod {pkg} has multiple {defType} with duplicate defNames (Skipping).",
                variantLabel: defName,
                variantNoun: "Defs");
        }

        m = CrossRefWanterRegex.Match(firstLine);
        if (m.Success)
        {
            var refType = m.Groups[1].Value;
            var defName = m.Groups[2].Value;
            var wanter = m.Groups[3].Value;
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"CrossRefWanter|{refType}|{wanter}",
                displayMessage: $"Could not resolve cross-reference to {refType} (wanter={wanter}).",
                variantLabel: defName,
                variantNoun: "Defs");
        }

        m = CrossRefGiveToRegex.Match(firstLine);
        if (m.Success)
        {
            var refType = m.Groups[1].Value;
            var defName = m.Groups[2].Value;
            var targetType = m.Groups[3].Value;
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"CrossRefGiveTo|{refType}|{targetType}",
                displayMessage: $"Could not resolve cross-reference: Missing {refType} for {targetType}.",
                variantLabel: defName,
                variantNoun: "Defs");
        }

        m = ConfigErrorRegex.Match(firstLine);
        if (m.Success)
        {
            var defName = m.Groups[1].Value.Trim();
            var detail = m.Groups[2].Value.Trim();
            var normalizedDetail = IsNoRaceDetail(defName, detail) ? "no race" : detail;
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"ConfigErr|{normalizedDetail}",
                displayMessage: $"Config error: {normalizedDetail}",
                variantLabel: defName,
                variantNoun: "Defs");
        }

        m = ExcConfigErrorsRegex.Match(firstLine);
        if (m.Success)
        {
            var defName = m.Groups[1].Value.Trim();
            var detail = m.Groups[2].Value.Trim();
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"ExcConfigErr|{detail}",
                displayMessage: $"Exception in ConfigErrors(): {detail}",
                variantLabel: defName,
                variantNoun: "Defs");
        }

        m = ErrResolveRefRegex.Match(firstLine);
        if (m.Success)
        {
            var defName = m.Groups[1].Value.Trim();
            var detail = m.Groups[2].Value.Trim();
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"ErrResolveRef|{detail}",
                displayMessage: $"Error while resolving references for def: {detail}",
                variantLabel: defName,
                variantNoun: "Defs");
        }

        m = ParsedAsIntRegex.Match(firstLine);
        if (m.Success)
        {
            var number = m.Groups[1].Value;
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: "ParsedAsInt",
                displayMessage: "Parsed decimal value as int.",
                variantLabel: number,
                variantNoun: "values");
        }

        m = LoadTexture2DRegex.Match(firstLine);
        if (m.Success)
        {
            return NormalizeTexture(
                m.Groups[1].Value,
                "Tex2D",
                "Could not load Texture2D under '{0}/...' in any active mod or in base resources.",
                "textures");
        }

        m = FindAnyTexturesRegex.Match(firstLine);
        if (m.Success)
        {
            return NormalizeTexture(
                m.Groups[1].Value,
                "FindTex",
                "Failed to find any textures under '{0}/...'.",
                "textures");
        }

        m = CollectionNoTexturesRegex.Match(firstLine);
        if (m.Success)
        {
            return NormalizeTexture(
                m.Groups[1].Value,
                "ColNoTex",
                "Collection cannot init: No textures found under '{0}/...'.",
                "paths");
        }

        m = SerializeDefXmlRegex.Match(firstLine);
        if (m.Success)
        {
            var defName = m.Groups[1].Value;
            var field = m.Groups[2].Value;
            var parentName = m.Groups[3].Value;
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"SerializeDefXML|{parentName}",
                displayMessage: $"[SerializeDefXML] Fields keep C# default while parent '{parentName}' overrides them (elided in generated XML).",
                variantLabel: $"{defName}.{field}",
                variantNoun: "fields");
        }

        m = AddingDuplicateDefRegex.Match(firstLine);
        if (m.Success)
        {
            var defType = m.Groups[1].Value;
            var defName = m.Groups[2].Value;
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"AddDupDef|{defType}",
                displayMessage: $"Adding duplicate {defType} defNames.",
                variantLabel: defName,
                variantNoun: "Defs");
        }

        m = ErrorInitModDefRegex.Match(firstLine);
        if (m.Success)
        {
            var defName = m.Groups[1].Value.Trim();
            var modName = m.Groups[2].Value.Trim();
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"ErrInitModDef|{modName}",
                displayMessage: $"Error while initializing Defs from mod '{modName}'.",
                variantLabel: defName,
                variantNoun: "Defs");
        }

        m = JobDriverPhaseRegex.Match(firstLine);
        if (m.Success)
        {
            var phase = m.Groups[1].Value.Trim();
            var pawn = m.Groups[2].Value.Trim();
            var driver = m.Groups[3].Value.Trim();
            var jobDef = m.Groups[5].Success ? m.Groups[5].Value.Trim() : string.Empty;
            var secondLine = ExtractSecondLine(message, lineEnd);
            var exHeader = IsExceptionSummaryLine(secondLine) ? secondLine : string.Empty;
            var jobPart = string.IsNullOrEmpty(jobDef) ? string.Empty : $", job={jobDef}";
            var exPart = string.IsNullOrEmpty(exHeader) ? string.Empty : $": {exHeader}";
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"JobDriverTick|{phase}|{driver}|{jobDef}|{exHeader}",
                displayMessage: $"Exception in JobDriver {phase} (driver={driver}{jobPart}){exPart}",
                variantLabel: pawn,
                variantNoun: "pawns");
        }

        m = JobDriverToilRegex.Match(firstLine);
        if (m.Success)
        {
            var toilDesc = m.Groups[1].Value.Trim();
            var pawn = m.Groups[2].Value.Trim();
            var driver = m.Groups[3].Value.Trim();
            var jobDef = m.Groups[5].Success ? m.Groups[5].Value.Trim() : string.Empty;
            var secondLine = ExtractSecondLine(message, lineEnd);
            var exHeader = IsExceptionSummaryLine(secondLine) ? secondLine : string.Empty;
            var jobPart = string.IsNullOrEmpty(jobDef) ? string.Empty : $", job={jobDef}";
            var exPart = string.IsNullOrEmpty(exHeader) ? string.Empty : $": {exHeader}";
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"JobDriverToil|{toilDesc}|{driver}|{jobDef}|{exHeader}",
                displayMessage: $"JobDriver threw exception in {toilDesc} (driver={driver}{jobPart}){exPart}",
                variantLabel: pawn,
                variantNoun: "pawns");
        }

        m = ExcTickingThingRegex.Match(firstLine);
        if (m.Success)
        {
            var prefix = m.Groups[1].Value;
            var digits = m.Groups[2].Value;
            var detail = m.Groups[3].Value.Trim();
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"ExcTicking|{prefix}|{detail}",
                displayMessage: $"Exception ticking {prefix}*: {detail}",
                variantLabel: $"{prefix}{digits}",
                variantNoun: "things");
        }

        m = ExcScribeRegex.Match(firstLine);
        if (m.Success)
        {
            var op = m.Groups[1].Value;
            var typeName = m.Groups[2].Value;
            var rawArgs = m.Groups[3].Value.Trim();
            var detail = m.Groups[4].Value.Trim();
            var normalizedArgs = NormalizeScribeArgs(rawArgs);
            if (!string.Equals(normalizedArgs, rawArgs, StringComparison.Ordinal))
            {
                return new NormalizedErrorPattern(
                    isCollapsed: true,
                    groupKey: $"ExcScribe|{op}|{typeName}|{normalizedArgs}|{detail}",
                    displayMessage: $"Exception while {op} {typeName}({normalizedArgs}): {detail}",
                    variantLabel: rawArgs,
                    variantNoun: "objects");
            }
        }

        m = ReleaseDestroyedThingRegex.Match(firstLine);
        if (m.Success)
        {
            var prefix = m.Groups[1].Value;
            var digits = m.Groups[2].Value;
            var pawn = m.Groups[3].Value.Trim();
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"ReleaseDestroyed|{prefix}",
                displayMessage: $"Releasing destroyed thing {prefix}* for pawns.",
                variantLabel: $"{prefix}{digits} ({pawn})",
                variantNoun: "instances");
        }

        m = NotDeepSavedRegex.Match(firstLine);
        if (m.Success)
        {
            var prefix = m.Groups[1].Value;
            var digits = m.Groups[2].Value;
            var node = m.Groups[3].Value.Trim();
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"NotDeepSaved|{prefix}|{node}",
                displayMessage: $"Object with load ID {prefix}* is referenced (xml node name: {node}) but is not deep-saved. This will cause errors during loading.",
                variantLabel: $"{prefix}{digits}",
                variantNoun: "objects");
        }

        m = ModSkippedRegex.Match(firstLine);
        if (m.Success)
        {
            var prefix = m.Groups[1].Value.Trim();
            var target = m.Groups[2].Value.Trim();
            var detail = m.Groups[3].Value.Trim();
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"ModSkipped|{prefix}|{detail}",
                displayMessage: $"{prefix}: {detail}",
                variantLabel: target,
                variantNoun: "targets");
        }

        return new NormalizedErrorPattern(
            isCollapsed: false,
            groupKey: message,
            displayMessage: message,
            variantLabel: null,
            variantNoun: null);
    }

    private static string ExtractSecondLine(string message, int firstLineEnd)
    {
        if (firstLineEnd < 0 || firstLineEnd >= message.Length)
        {
            return string.Empty;
        }

        var start = firstLineEnd;
        while (start < message.Length && (message[start] == '\r' || message[start] == '\n'))
        {
            start++;
        }

        if (start >= message.Length)
        {
            return string.Empty;
        }

        var end = message.IndexOfAny(new[] { '\r', '\n' }, start);
        var line = end >= 0 ? message.Substring(start, end - start) : message.Substring(start);
        return line.Trim();
    }

    private static bool IsExceptionSummaryLine(string line) =>
        !string.IsNullOrEmpty(line) &&
        !line.StartsWith("at ", StringComparison.OrdinalIgnoreCase) &&
        !line.StartsWith("[Ref ", StringComparison.OrdinalIgnoreCase) &&
        !line.StartsWith("- ", StringComparison.Ordinal) &&
        line.ContainsOrdinal("Exception");

    private static string NormalizeScribeArgs(string rawArgs)
    {
        var normalized = ScribeCoordsRegex.Replace(rawArgs, string.Empty);
        normalized = TrailingDigitsRegex.Replace(normalized, "$1");
        return normalized.Trim();
    }

    private static NormalizedErrorPattern NormalizeTexture(
        string rawPath,
        string keyPrefix,
        string displayTemplate,
        string variantNoun)
    {
        var path = rawPath.Trim();
        var prefix = ExtractTextureGroupPrefix(path);
        return new NormalizedErrorPattern(
            isCollapsed: true,
            groupKey: $"{keyPrefix}|{prefix}",
            displayMessage: string.Format(displayTemplate, prefix),
            variantLabel: path,
            variantNoun: variantNoun);
    }

    private static string ExtractTextureGroupPrefix(string path)
    {
        var parts = path.Trim().Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 1)
        {
            return "root";
        }

        if (string.Equals(parts[0], "Things", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(parts[0], "Terrain", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(parts[0], "Terrains", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(parts[0], "UI", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(parts[0], "World", StringComparison.OrdinalIgnoreCase))
        {
            return $"{parts[0]}/{parts[1]}";
        }

        return parts[0];
    }

    private static bool IsNoRaceDetail(string defName, string detail) =>
        string.Equals(detail, "no race", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(detail, $"{defName} has no race", StringComparison.OrdinalIgnoreCase) ||
        detail.EndsWith(" has no race", StringComparison.OrdinalIgnoreCase);
}
