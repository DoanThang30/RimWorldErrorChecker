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
        new(@"^Failed to find any textures at ([^\s]+)(?:\s+while constructing\b.*)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CollectionNoTexturesRegex =
        new(@"^Collection cannot init:\s*No textures found at path ([^\s]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SerializeDefXmlRegex =
        new(@"^\[SerializeDefXML\]\s+([^\s.]+)\.([^\s]+)\s+keeps the C# default but parent '([^']+)' sets\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex AddingDuplicateDefRegex =
        new(@"^Adding duplicate ([^\s]+) name:\s*([^\s]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ErrorInitModDefRegex =
        new(@"^Error while initializing '([^']+)' from mod '([^']+)':\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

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
            var path = m.Groups[1].Value.Trim();
            var prefix = ExtractTextureGroupPrefix(path);
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"Tex2D|{prefix}",
                displayMessage: $"Could not load Texture2D under '{prefix}/...' in any active mod or in base resources.",
                variantLabel: path,
                variantNoun: "textures");
        }

        m = FindAnyTexturesRegex.Match(firstLine);
        if (m.Success)
        {
            var path = m.Groups[1].Value.Trim();
            var prefix = ExtractTextureGroupPrefix(path);
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"FindTex|{prefix}",
                displayMessage: $"Failed to find any textures under '{prefix}/...'.",
                variantLabel: path,
                variantNoun: "textures");
        }

        m = CollectionNoTexturesRegex.Match(firstLine);
        if (m.Success)
        {
            var path = m.Groups[1].Value.Trim();
            var prefix = ExtractTextureGroupPrefix(path);
            return new NormalizedErrorPattern(
                isCollapsed: true,
                groupKey: $"ColNoTex|{prefix}",
                displayMessage: $"Collection cannot init: No textures found under '{prefix}/...'.",
                variantLabel: path,
                variantNoun: "paths");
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

        return new NormalizedErrorPattern(
            isCollapsed: false,
            groupKey: message,
            displayMessage: message,
            variantLabel: null,
            variantNoun: null);
    }

    private static string ExtractTextureGroupPrefix(string path)
    {
        var parts = path.Trim().Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return "root";
        }

        if (parts.Length >= 2 &&
            (string.Equals(parts[0], "Things", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(parts[0], "Terrain", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(parts[0], "Terrains", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(parts[0], "UI", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(parts[0], "World", StringComparison.OrdinalIgnoreCase)))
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
