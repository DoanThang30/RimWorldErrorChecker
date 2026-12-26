using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RimErrorChecker.Core;
using RimErrorChecker.Models;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimErrorChecker.UI;

public sealed class Dialog_ErrorChecker : Window
{
    private const float HeaderHeight = 32f;
    private const float FilterBarHeight = 28f;
    private const float ModBarHeight = 32f;
    private const float LeftPaneWidth = 290f;
    private const float ColumnGap = 12f;
    private const float ScrollbarReserve = 18f;
    private const float CardGap = 10f;

    private static readonly Color ErrorColor = new(1f, 0.42f, 0.42f);
    private static readonly Color WarningColor = new(1f, 0.85f, 0.35f);
    private static readonly Color MutedColor = new(0.72f, 0.72f, 0.72f);
    private static readonly Color ConflictColor = new(1f, 0.65f, 0.25f);
    private static readonly Color FixColor = new(0.65f, 0.92f, 0.68f);
    private static readonly Color SourceColor = new(0.62f, 0.82f, 1f);
    private static readonly Color CardBgColor = new(0.11f, 0.12f, 0.14f, 0.92f);
    private static readonly Color CardBorderColor = new(0.32f, 0.34f, 0.38f, 0.9f);
    private static readonly Color TraceBgColor = new(0.06f, 0.06f, 0.08f, 0.95f);

    private enum ConfidenceFilter
    {
        All = 0,
        HighOnly = 1,
        MedOrHigh = 2
    }

    private string? _selectedModId;
    private bool _showWarnings = true;
    private string _searchQuery = string.Empty;
    private ConfidenceFilter _confidenceFilter = ConfidenceFilter.All;
    private Vector2 _leftScroll = Vector2.zero;
    private Vector2 _rightScroll = Vector2.zero;
    private readonly HashSet<string> _expandedKeys = new(StringComparer.Ordinal);
    private int _expandedRevision;

    // Height cache for viewport culling.
    private int _cachedVersion = -1;
    private string _cachedFilterKey = string.Empty;
    private float _cachedViewWidth = -1f;
    private int _cachedExpandedRev = -1;
    private List<CapturedError> _cachedFiltered = new();
    private float[] _cachedHeights = Array.Empty<float>();
    private float[] _cachedOffsets = Array.Empty<float>();
    private float _cachedTotalHeight;

    private sealed class ModGroupSummary
    {
        public string PackageId { get; set; } = string.Empty;
        public string ModName { get; set; } = string.Empty;
        public string RootDir { get; set; } = string.Empty;
        public int LoadOrder { get; set; } = -1;
        public int Errors { get; set; }
        public int Warnings { get; set; }
    }

    public override Vector2 InitialSize => new(1100f, 700f);

    public Dialog_ErrorChecker()
    {
        doCloseX = true;
        draggable = true;
        resizeable = true;
        absorbInputAroundWindow = false;
        onlyOneOfTypeAllowed = true;
    }

    public override void DoWindowContents(Rect inRect)
    {
        var oldFont = Text.Font;
        var oldAnchor = Text.Anchor;
        var oldColor = GUI.color;
        var oldWrap = Text.WordWrap;

        try
        {
            var allItems = ErrorStore.GetSnapshot();
            var visibleItems = ApplyBaseFilters(allItems);

            var totalErrors = allItems.Count(e => e.Severity == ErrorSeverity.Error);
            var totalWarnings = allItems.Count(e => e.Severity == ErrorSeverity.Warning);

            DrawHeader(new Rect(inRect.x, inRect.y, inRect.width, HeaderHeight), totalErrors, totalWarnings, visibleItems);

            var filterY = inRect.y + HeaderHeight + 4f;
            DrawFilterBar(new Rect(inRect.x, filterY, inRect.width, FilterBarHeight));

            var dividerY = filterY + FilterBarHeight + 6f;
            Widgets.DrawLineHorizontal(inRect.x, dividerY, inRect.width);

            var bodyTop = dividerY + 8f;
            var bodyHeight = Math.Max(40f, inRect.yMax - bodyTop);

            var leftRect = new Rect(inRect.x, bodyTop, Math.Min(LeftPaneWidth, inRect.width * 0.34f), bodyHeight);
            var rightX = leftRect.xMax + ColumnGap;
            var rightRect = new Rect(rightX, bodyTop, Math.Max(100f, inRect.xMax - rightX), bodyHeight);

            var groups = BuildModGroups(visibleItems);
            ModGroupSummary? selectedGroup = null;
            if (_selectedModId != null)
            {
                selectedGroup = groups.FirstOrDefault(g => string.Equals(g.PackageId, _selectedModId, StringComparison.OrdinalIgnoreCase));
                if (selectedGroup == null)
                {
                    _selectedModId = null;
                }
            }

            DrawLeftPane(leftRect, groups, visibleItems.Count);

            var listRect = rightRect;
            if (selectedGroup != null)
            {
                DrawSelectedModBar(new Rect(rightRect.x, rightRect.y, rightRect.width, ModBarHeight), selectedGroup);
                listRect = new Rect(rightRect.x, rightRect.y + ModBarHeight + 6f, rightRect.width, Math.Max(40f, rightRect.height - ModBarHeight - 6f));
            }

            DrawRightPane(listRect, visibleItems);
        }
        finally
        {
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            Text.WordWrap = oldWrap;
            GUI.color = oldColor;
        }
    }

    private List<CapturedError> ApplyBaseFilters(List<CapturedError> allItems)
    {
        IEnumerable<CapturedError> query = allItems;

        if (!_showWarnings)
        {
            query = query.Where(e => e.Severity == ErrorSeverity.Error);
        }

        if (_confidenceFilter == ConfidenceFilter.HighOnly)
        {
            query = query.Where(e => e.Confidence == BlameConfidence.High);
        }
        else if (_confidenceFilter == ConfidenceFilter.MedOrHigh)
        {
            query = query.Where(e => e.Confidence >= BlameConfidence.Medium);
        }

        var trimmed = _searchQuery.Trim();
        if (trimmed.Length > 0)
        {
            query = query.Where(e =>
                e.Message.ContainsIgnoreCase(trimmed) ||
                e.BlamedModName.ContainsIgnoreCase(trimmed) ||
                e.BlamedPackageId.ContainsIgnoreCase(trimmed) ||
                e.SourceFile.ContainsIgnoreCase(trimmed) ||
                e.SourceXPath.ContainsIgnoreCase(trimmed) ||
                e.BlameReason.ContainsIgnoreCase(trimmed));
        }

        return query.ToList();
    }

    private void DrawHeader(Rect rect, int totalErrors, int totalWarnings, List<CapturedError> visibleItems)
    {
        Text.Font = GameFont.Medium;
        Text.Anchor = TextAnchor.MiddleLeft;
        var titleRect = new Rect(rect.x, rect.y, Math.Max(220f, rect.width - 340f), rect.height);
        Widgets.Label(titleRect, $"RimErrorChecker — {totalErrors} errors, {totalWarnings} warnings");

        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.MiddleLeft;

        var cursorX = rect.xMax - 36f;

        var clearRect = new Rect(cursorX - 72f, rect.y + 3f, 72f, 26f);
        cursorX = clearRect.x - 8f;
        if (Widgets.ButtonText(clearRect, "Clear"))
        {
            ErrorStore.Clear();
            ErrorHudOverlay.ResetDismiss();
            _selectedModId = null;
            _expandedKeys.Clear();
            _expandedRevision++;
        }

        var copyRect = new Rect(cursorX - 110f, rect.y + 3f, 110f, 26f);
        cursorX = copyRect.x - 8f;
        if (Widgets.ButtonText(copyRect, "Copy Report"))
        {
            GUIUtility.systemCopyBuffer = BuildMarkdownReport(visibleItems);
            Messages.Message("RimErrorChecker report copied to clipboard.", MessageTypeDefOf.TaskCompletion, false);
        }

        var reanalyzeRect = new Rect(cursorX - 96f, rect.y + 3f, 96f, 26f);
        if (Widgets.ButtonText(reanalyzeRect, "Re-analyze"))
        {
            ErrorStore.BackfillExistingMessages();
            ErrorStore.ReanalyzeAll();
        }
    }

    private void DrawFilterBar(Rect rect)
    {
        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.MiddleLeft;

        var searchLabelRect = new Rect(rect.x, rect.y, 52f, rect.height);
        Widgets.Label(searchLabelRect, "Search:");

        var searchWidth = Math.Max(140f, rect.width - 372f);
        var searchRect = new Rect(searchLabelRect.xMax + 4f, rect.y + 2f, searchWidth, rect.height - 4f);
        _searchQuery = Widgets.TextField(searchRect, _searchQuery);

        var confLabel = _confidenceFilter switch
        {
            ConfidenceFilter.HighOnly => "Confidence: High",
            ConfidenceFilter.MedOrHigh => "Confidence: Med+",
            _ => "Confidence: All"
        };
        var confRect = new Rect(searchRect.xMax + 10f, rect.y + 1f, 148f, rect.height - 2f);
        if (Widgets.ButtonText(confRect, confLabel))
        {
            _confidenceFilter = (ConfidenceFilter)(((int)_confidenceFilter + 1) % 3);
            _rightScroll = Vector2.zero;
        }

        var checkRect = new Rect(confRect.xMax + 14f, rect.y + 2f, 136f, rect.height - 4f);
        Widgets.CheckboxLabeled(checkRect, "Show Warnings", ref _showWarnings);
    }

    private void DrawSelectedModBar(Rect rect, ModGroupSummary group)
    {
        Widgets.DrawBoxSolidWithOutline(rect, CardBgColor, CardBorderColor);
        var inner = rect.ContractedBy(8f, 4f);

        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.MiddleLeft;
        Text.WordWrap = false;

        var hasFolder = !string.IsNullOrEmpty(group.RootDir) && Directory.Exists(group.RootDir);
        var btnsWidth = hasFolder ? 256f : 128f;
        var orderPrefix = group.LoadOrder >= 0 ? $"#{group.LoadOrder}  " : string.Empty;
        var infoRect = new Rect(inner.x, inner.y, Math.Max(40f, inner.width - btnsWidth - 8f), inner.height);
        Widgets.LabelEllipses(infoRect, $"{orderPrefix}{group.ModName} ({group.PackageId})");

        var cursorX = inner.xMax;
        if (hasFolder)
        {
            var openBtnRect = new Rect(cursorX - 122f, inner.y, 122f, inner.height);
            cursorX = openBtnRect.x - 6f;
            if (Widgets.ButtonText(openBtnRect, "Open Mod Folder"))
            {
                OpenFolderSafe(group.RootDir);
            }
        }

        var copyIdRect = new Rect(cursorX - 122f, inner.y, 122f, inner.height);
        if (Widgets.ButtonText(copyIdRect, "Copy PackageId"))
        {
            GUIUtility.systemCopyBuffer = group.PackageId;
            Messages.Message($"Copied '{group.PackageId}' for RimSort.", MessageTypeDefOf.TaskCompletion, false);
        }

        Text.WordWrap = true;
    }

    private static void OpenFolderSafe(string dir)
    {
        try
        {
            var activeMods = LoadedModManager.RunningModsListForReading;
            var allowedRoots = activeMods?.Select(m => m?.RootDir);
            if (!SafePathHelper.TryBuildAllowedFolderUri(dir, allowedRoots, out var fileUri))
            {
                Log.Warning($"[RimErrorChecker] Refused to open unrecognized or invalid folder path: '{dir}'");
                return;
            }

            Application.OpenURL(fileUri);
        }
        catch (Exception ex)
        {
            Log.Warning($"[RimErrorChecker] Could not open folder '{dir}': {ex.Message}");
        }
    }

    private void DrawLeftPane(Rect outRect, List<ModGroupSummary> groups, int totalVisible)
    {
        Widgets.DrawMenuSection(outRect);
        var inner = outRect.ContractedBy(4f);

        const float rowHeight = 46f;
        const float rowGap = 4f;
        var totalRows = 1 + groups.Count;
        var viewHeight = Math.Max(inner.height, totalRows * (rowHeight + rowGap));
        var viewRect = new Rect(0f, 0f, Math.Max(10f, inner.width - ScrollbarReserve), viewHeight);

        Widgets.BeginScrollView(inner, ref _leftScroll, viewRect);
        try
        {
            var y = 0f;

            var allRect = new Rect(0f, y, viewRect.width, rowHeight);
            DrawModRow(allRect, "All Mods", "Show every filtered entry", totalVisible, -1, _selectedModId == null);
            if (Widgets.ButtonInvisible(allRect))
            {
                _selectedModId = null;
                _rightScroll = Vector2.zero;
            }
            y += rowHeight + rowGap;

            foreach (var group in groups)
            {
                var rowRect = new Rect(0f, y, viewRect.width, rowHeight);
                var selected = string.Equals(_selectedModId, group.PackageId, StringComparison.OrdinalIgnoreCase);
                DrawModRow(rowRect, group.ModName, group.PackageId, group.Errors, group.Warnings, selected);
                if (Widgets.ButtonInvisible(rowRect))
                {
                    _selectedModId = group.PackageId;
                    _rightScroll = Vector2.zero;
                }
                y += rowHeight + rowGap;
            }
        }
        finally
        {
            Widgets.EndScrollView();
        }
    }

    private static void DrawModRow(Rect rect, string title, string subtitle, int errors, int warnings, bool selected)
    {
        if (selected)
        {
            Widgets.DrawHighlightSelected(rect);
        }
        else
        {
            Widgets.DrawHighlightIfMouseover(rect);
        }

        var padded = rect.ContractedBy(6f, 4f);
        Text.WordWrap = false;

        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.UpperLeft;
        var countText = warnings < 0 ? $"({errors})" : $"E:{errors} W:{warnings}";
        const float countWidth = 76f;

        Widgets.LabelEllipses(new Rect(padded.x, padded.y, Math.Max(20f, padded.width - countWidth), 22f), title);

        Text.Font = GameFont.Tiny;
        Text.Anchor = TextAnchor.UpperRight;
        GUI.color = warnings >= 0 && errors > 0 ? ErrorColor : MutedColor;
        Widgets.Label(new Rect(padded.xMax - countWidth, padded.y + 2f, countWidth, 20f), countText);

        Text.Anchor = TextAnchor.LowerLeft;
        GUI.color = MutedColor;
        Widgets.LabelEllipses(new Rect(padded.x, padded.yMax - 18f, padded.width, 18f), subtitle);

        GUI.color = Color.white;
        Text.WordWrap = true;
    }

    private void DrawRightPane(Rect outRect, List<CapturedError> visibleItems)
    {
        var viewWidth = Math.Max(120f, outRect.width - ScrollbarReserve);
        const float cardPad = 10f;
        var contentWidth = Math.Max(80f, viewWidth - cardPad * 2f);

        var filterKey = $"{_selectedModId}|{_showWarnings}|{(int)_confidenceFilter}|{_searchQuery}";
        var version = ErrorStore.Version;

        if (version != _cachedVersion ||
            !string.Equals(filterKey, _cachedFilterKey, StringComparison.Ordinal) ||
            Math.Abs(viewWidth - _cachedViewWidth) > 0.5f ||
            _expandedRevision != _cachedExpandedRev)
        {
            RebuildLayoutCache(visibleItems, contentWidth, cardPad, viewWidth, filterKey, version);
        }

        if (_cachedFiltered.Count == 0)
        {
            Widgets.DrawMenuSection(outRect);
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color = MutedColor;
            Widgets.Label(outRect, "No matching errors or warnings.");
            GUI.color = Color.white;
            return;
        }

        var viewRect = new Rect(0f, 0f, viewWidth, Math.Max(outRect.height, _cachedTotalHeight));
        Widgets.BeginScrollView(outRect, ref _rightScroll, viewRect);
        try
        {
            var visibleTop = _rightScroll.y;
            var visibleBottom = visibleTop + outRect.height;

            for (var i = 0; i < _cachedFiltered.Count; i++)
            {
                var cardTop = _cachedOffsets[i];
                var cardHeight = _cachedHeights[i];
                if (cardTop + cardHeight < visibleTop)
                {
                    continue;
                }

                if (cardTop > visibleBottom)
                {
                    break;
                }

                DrawErrorCard(new Rect(0f, cardTop, viewWidth, cardHeight), _cachedFiltered[i], cardPad);
            }
        }
        finally
        {
            Widgets.EndScrollView();
        }
    }

    private void RebuildLayoutCache(
        List<CapturedError> visibleItems,
        float contentWidth,
        float cardPad,
        float viewWidth,
        string filterKey,
        int version)
    {
        var filtered = _selectedModId == null
            ? visibleItems
            : visibleItems.Where(e => string.Equals(e.BlamedPackageId, _selectedModId, StringComparison.OrdinalIgnoreCase)).ToList();

        filtered = filtered
            .OrderByDescending(e => e.Severity == ErrorSeverity.Error)
            .ThenByDescending(e => e.Count)
            .ThenByDescending(e => e.Confidence)
            .ToList();

        var heights = new float[filtered.Count];
        var offsets = new float[filtered.Count];
        var y = 0f;

        for (var i = 0; i < filtered.Count; i++)
        {
            offsets[i] = y;
            var h = MeasureCardHeight(filtered[i], contentWidth, cardPad);
            heights[i] = h;
            y += h + CardGap;
        }

        _cachedFiltered = filtered;
        _cachedHeights = heights;
        _cachedOffsets = offsets;
        _cachedTotalHeight = y;
        _cachedVersion = version;
        _cachedFilterKey = filterKey;
        _cachedViewWidth = viewWidth;
        _cachedExpandedRev = _expandedRevision;
    }

    private float MeasureCardHeight(CapturedError entry, float contentWidth, float pad)
    {
        Text.WordWrap = true;

        var h = pad;
        h += 24f; // header row
        h += 4f;

        Text.Font = GameFont.Small;
        h += Text.CalcHeight(entry.Message, contentWidth) + 6f;

        Text.Font = GameFont.Tiny;
        var blameLine = $"Blame [{entry.Confidence}]: {entry.BlameReason}";
        h += Text.CalcHeight(blameLine, contentWidth) + 4f;

        if (!string.IsNullOrEmpty(entry.SourceFile) || !string.IsNullOrEmpty(entry.SourceXPath))
        {
            h += Text.CalcHeight(FormatSourceLine(entry), contentWidth) + 4f;
        }

        if (entry.ConflictingHarmonyMods.Count >= 2)
        {
            var conflictLine = $"Harmony conflict candidates: {string.Join(", ", entry.ConflictingHarmonyMods)}";
            h += Text.CalcHeight(conflictLine, contentWidth) + 4f;
        }

        if (entry.SuggestedFixes.Count > 0)
        {
            h += 18f;
            foreach (var fix in entry.SuggestedFixes)
            {
                h += Text.CalcHeight($"• {fix}", contentWidth - 8f) + 2f;
            }
        }

        if (_expandedKeys.Contains(entry.Key) && !string.IsNullOrWhiteSpace(entry.StackTrace))
        {
            h += 6f;
            h += Text.CalcHeight(entry.StackTrace, contentWidth - 12f) + 12f;
        }

        h += pad;
        return h;
    }

    private void DrawErrorCard(Rect cardRect, CapturedError entry, float pad)
    {
        Widgets.DrawBoxSolidWithOutline(cardRect, CardBgColor, CardBorderColor);

        var x = cardRect.x + pad;
        var y = cardRect.y + pad;
        var w = cardRect.width - pad * 2f;

        var isError = entry.Severity == ErrorSeverity.Error;
        var tag = isError ? "[ERROR]" : "[WARN]";
        var tagColor = isError ? ErrorColor : WarningColor;

        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.MiddleLeft;
        Text.WordWrap = false;

        const float rightBtnSpace = 148f;
        var headerTextRect = new Rect(x, y, Math.Max(40f, w - rightBtnSpace), 22f);
        GUI.color = tagColor;
        const float tagWidth = 62f;
        Widgets.Label(new Rect(headerTextRect.x, headerTextRect.y, tagWidth, 22f), tag);

        GUI.color = Color.white;
        var countPrefix = entry.Count > 1 ? $"x{entry.Count}  " : string.Empty;
        Widgets.LabelEllipses(
            new Rect(headerTextRect.x + tagWidth, headerTextRect.y, Math.Max(20f, headerTextRect.width - tagWidth), 22f),
            $"{countPrefix}{entry.BlamedModName} ({entry.BlamedPackageId})");

        var traceExpanded = _expandedKeys.Contains(entry.Key);
        var hasTrace = !string.IsNullOrWhiteSpace(entry.StackTrace);

        var copyBtnRect = new Rect(cardRect.xMax - pad - 64f, y, 64f, 22f);
        if (Widgets.ButtonText(copyBtnRect, "Copy"))
        {
            GUIUtility.systemCopyBuffer = BuildSingleErrorReport(entry);
            Messages.Message("Error entry copied to clipboard.", MessageTypeDefOf.TaskCompletion, false);
        }

        if (hasTrace)
        {
            var traceBtnRect = new Rect(copyBtnRect.x - 74f, y, 68f, 22f);
            if (Widgets.ButtonText(traceBtnRect, traceExpanded ? "Hide" : "Trace"))
            {
                if (traceExpanded)
                {
                    _expandedKeys.Remove(entry.Key);
                }
                else
                {
                    _expandedKeys.Add(entry.Key);
                }

                _expandedRevision++;
            }
        }

        y += 28f;
        Text.WordWrap = true;
        Text.Anchor = TextAnchor.UpperLeft;

        Text.Font = GameFont.Small;
        GUI.color = Color.white;
        var msgHeight = Text.CalcHeight(entry.Message, w);
        Widgets.Label(new Rect(x, y, w, msgHeight), entry.Message);
        y += msgHeight + 6f;

        Text.Font = GameFont.Tiny;
        GUI.color = MutedColor;
        var blameLine = $"Blame [{entry.Confidence}]: {entry.BlameReason}";
        var blameHeight = Text.CalcHeight(blameLine, w);
        Widgets.Label(new Rect(x, y, w, blameHeight), blameLine);
        y += blameHeight + 4f;

        if (!string.IsNullOrEmpty(entry.SourceFile) || !string.IsNullOrEmpty(entry.SourceXPath))
        {
            GUI.color = SourceColor;
            var sourceLine = FormatSourceLine(entry);
            var sourceHeight = Text.CalcHeight(sourceLine, w);
            Widgets.Label(new Rect(x, y, w, sourceHeight), sourceLine);
            y += sourceHeight + 4f;
        }

        if (entry.ConflictingHarmonyMods.Count >= 2)
        {
            GUI.color = ConflictColor;
            var conflictLine = $"Harmony conflict candidates: {string.Join(", ", entry.ConflictingHarmonyMods)}";
            var conflictHeight = Text.CalcHeight(conflictLine, w);
            Widgets.Label(new Rect(x, y, w, conflictHeight), conflictLine);
            y += conflictHeight + 4f;
        }

        if (entry.SuggestedFixes.Count > 0)
        {
            GUI.color = FixColor;
            Widgets.Label(new Rect(x, y, w, 18f), "Potential Fixes:");
            y += 18f;

            GUI.color = Color.white;
            foreach (var fix in entry.SuggestedFixes)
            {
                var bullet = $"• {fix}";
                var fixHeight = Text.CalcHeight(bullet, w - 8f);
                Widgets.Label(new Rect(x + 8f, y, w - 8f, fixHeight), bullet);
                y += fixHeight + 2f;
            }
        }

        if (traceExpanded && hasTrace)
        {
            y += 6f;
            var traceTextHeight = Text.CalcHeight(entry.StackTrace, w - 12f);
            var traceBox = new Rect(x, y, w, traceTextHeight + 12f);
            Widgets.DrawBoxSolid(traceBox, TraceBgColor);
            GUI.color = MutedColor;
            Widgets.Label(traceBox.ContractedBy(6f), entry.StackTrace);
        }

        GUI.color = Color.white;
    }

    private static string FormatSourceLine(CapturedError entry)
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

    private static List<ModGroupSummary> BuildModGroups(List<CapturedError> items)
    {
        return items
            .GroupBy(e => e.BlamedPackageId, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                return new ModGroupSummary
                {
                    PackageId = first.BlamedPackageId,
                    ModName = first.BlamedModName,
                    RootDir = first.BlamedModRootDir,
                    LoadOrder = first.BlamedModLoadOrder,
                    Errors = g.Count(e => e.Severity == ErrorSeverity.Error),
                    Warnings = g.Count(e => e.Severity == ErrorSeverity.Warning)
                };
            })
            .OrderByDescending(g => g.Errors)
            .ThenByDescending(g => g.Warnings)
            .ThenBy(g => g.ModName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string BuildMarkdownReport(List<CapturedError> items)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# RimErrorChecker Report");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Total unique entries: {items.Count}");
        sb.AppendLine();

        var grouped = items
            .GroupBy(e => e.BlamedPackageId, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count(e => e.Severity == ErrorSeverity.Error))
            .ThenByDescending(g => g.Count());

        foreach (var group in grouped)
        {
            var sample = group.First();
            sb.AppendLine($"## {sample.BlamedModName} (`{sample.BlamedPackageId}`)");
            sb.AppendLine();

            foreach (var entry in group.OrderByDescending(e => e.Severity == ErrorSeverity.Error).ThenByDescending(e => e.Count))
            {
                AppendEntry(sb, entry);
            }
        }

        return sb.ToString();
    }

    private static string BuildSingleErrorReport(CapturedError entry)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"### {entry.BlamedModName} (`{entry.BlamedPackageId}`)");
        AppendEntry(sb, entry);
        return sb.ToString();
    }

    private static void AppendEntry(StringBuilder sb, CapturedError entry)
    {
        var sev = entry.Severity == ErrorSeverity.Error ? "ERROR" : "WARN";
        sb.AppendLine($"- **[{sev}]** (x{entry.Count}) — {entry.Message}");
        sb.AppendLine($"  - Blame (`{entry.Confidence}`): {entry.BlameReason}");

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
            sb.AppendLine("  - Stack trace:");
            sb.AppendLine("    ```");
            sb.AppendLine(entry.StackTrace.Trim());
            sb.AppendLine("    ```");
        }

        sb.AppendLine();
    }
}
