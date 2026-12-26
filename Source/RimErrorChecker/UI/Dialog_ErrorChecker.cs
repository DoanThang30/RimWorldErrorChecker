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
    private const float TabBarHeight = 28f;
    private const float FilterBarHeight = 28f;
    private const float ModBarHeight = 32f;
    private const float LeftPaneWidth = 290f;
    private const float ColumnGap = 12f;
    private const float ScrollbarReserve = 18f;
    private const float CardGap = 10f;
    private const float SpamRefreshIntervalSeconds = 0.5f;

    private static readonly Color ErrorColor = new(1f, 0.42f, 0.42f);
    private static readonly Color WarningColor = new(1f, 0.85f, 0.35f);
    private static readonly Color SpamColor = new(1f, 0.48f, 0.16f);
    private static readonly Color MutedColor = new(0.72f, 0.72f, 0.72f);
    private static readonly Color ConflictColor = new(1f, 0.65f, 0.25f);
    private static readonly Color FixColor = new(0.65f, 0.92f, 0.68f);
    private static readonly Color SourceColor = new(0.62f, 0.82f, 1f);
    private static readonly Color LowRiskColor = new(0.65f, 0.90f, 0.70f);
    private static readonly Color CardBgColor = new(0.11f, 0.12f, 0.14f, 0.92f);
    private static readonly Color CardBorderColor = new(0.32f, 0.34f, 0.38f, 0.9f);
    private static readonly Color TraceBgColor = new(0.06f, 0.06f, 0.08f, 0.95f);

    private enum ActiveTab
    {
        Errors = 0,
        Conflicts = 1
    }

    private enum ConfidenceFilter
    {
        All = 0,
        HighOnly = 1,
        MedOrHigh = 2
    }

    private ActiveTab _activeTab = ActiveTab.Errors;
    private string? _selectedModId;
    private string? _selectedConflictModId;
    private bool _showWarnings = true;
    private bool _spamOnly;
    private bool _showMuted;
    private string _searchQuery = string.Empty;
    private ConfidenceFilter _confidenceFilter = ConfidenceFilter.All;
    private Vector2 _leftScroll = Vector2.zero;
    private Vector2 _rightScroll = Vector2.zero;
    private Vector2 _conflictLeftScroll = Vector2.zero;
    private Vector2 _conflictRightScroll = Vector2.zero;
    private readonly HashSet<string> _expandedKeys = new(StringComparer.Ordinal);
    private int _expandedRevision;

    // Base snapshot/filter/group cache (Errors tab).
    private int _baseVersion = -1;
    private int _baseMuteVersion = -1;
    private string _baseFilterKey = string.Empty;
    private float _nextSpamRefreshTime;
    private bool _cachedHadActiveSpam;
    private int _baseCacheRevision;
    private int _cachedTotalErrors;
    private int _cachedTotalWarnings;
    private int _cachedMutedCount;
    private List<CapturedError> _cachedVisibleErrors = new();
    private List<ModGroupSummary> _cachedModGroups = new();

    // Height cache for viewport culling (Errors tab).
    private int _cachedLayoutBaseRev = -1;
    private string? _cachedLayoutModId;
    private float _cachedViewWidth = -1f;
    private int _cachedExpandedRev = -1;
    private List<CapturedError> _cachedFiltered = new();
    private float[] _cachedHeights = Array.Empty<float>();
    private float[] _cachedOffsets = Array.Empty<float>();
    private float _cachedTotalHeight;

    // Proactive Harmony conflict cache (Conflicts tab).
    private bool _conflictsScanned;
    private int _conflictsRevision;
    private List<HarmonyConflictInfo> _allConflicts = new();
    private int _conflictsBaseRev = -1;
    private string _conflictsBaseQuery = string.Empty;
    private int _conflictsFilteredRevision;
    private List<HarmonyConflictInfo> _cachedVisibleConflicts = new();
    private List<ConflictModSummary> _cachedConflictModGroups = new();
    private int _cachedConflictLayoutRev = -1;
    private string? _cachedConflictLayoutModId;
    private float _cachedConflictViewWidth = -1f;
    private List<HarmonyConflictInfo> _cachedConflictsFiltered = new();
    private float[] _cachedConflictHeights = Array.Empty<float>();
    private float[] _cachedConflictOffsets = Array.Empty<float>();
    private float _cachedConflictTotalHeight;

    private sealed class ModGroupSummary
    {
        public string PackageId { get; set; } = string.Empty;
        public string ModName { get; set; } = string.Empty;
        public string RootDir { get; set; } = string.Empty;
        public bool HasFolder { get; set; }
        public int LoadOrder { get; set; } = -1;
        public int Errors { get; set; }
        public int Warnings { get; set; }
    }

    private sealed class ConflictModSummary
    {
        public string PackageId { get; set; } = string.Empty;
        public string ModName { get; set; } = string.Empty;
        public int Count { get; set; }
        public int HighCount { get; set; }
    }

    public override Vector2 InitialSize => new(1120f, 710f);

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
            var nowTicks = DateTime.UtcNow.Ticks;
            EnsureErrorsBaseCache(nowTicks);

            DrawHeader(
                new Rect(inRect.x, inRect.y, inRect.width, HeaderHeight),
                _cachedTotalErrors,
                _cachedTotalWarnings,
                _cachedVisibleErrors);

            var tabY = inRect.y + HeaderHeight + 4f;
            DrawTabBar(new Rect(inRect.x, tabY, inRect.width, TabBarHeight));

            var filterY = tabY + TabBarHeight + 4f;
            if (_activeTab == ActiveTab.Errors)
            {
                DrawErrorFilterBar(new Rect(inRect.x, filterY, inRect.width, FilterBarHeight), _cachedMutedCount);
            }
            else
            {
                EnsureConflictsScanned();
                DrawConflictFilterBar(new Rect(inRect.x, filterY, inRect.width, FilterBarHeight));
            }

            var dividerY = filterY + FilterBarHeight + 6f;
            Widgets.DrawLineHorizontal(inRect.x, dividerY, inRect.width);

            var bodyTop = dividerY + 8f;
            var bodyHeight = Math.Max(40f, inRect.yMax - bodyTop);
            var leftRect = new Rect(inRect.x, bodyTop, Math.Min(LeftPaneWidth, inRect.width * 0.34f), bodyHeight);
            var rightX = leftRect.xMax + ColumnGap;
            var rightRect = new Rect(rightX, bodyTop, Math.Max(100f, inRect.xMax - rightX), bodyHeight);

            if (_activeTab == ActiveTab.Errors)
            {
                DrawErrorsBody(leftRect, rightRect, _cachedVisibleErrors, _cachedModGroups, nowTicks);
            }
            else
            {
                EnsureConflictsBaseCache();
                DrawConflictsBody(leftRect, rightRect, _cachedVisibleConflicts, _cachedConflictModGroups);
            }
        }
        finally
        {
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            Text.WordWrap = oldWrap;
            GUI.color = oldColor;
        }
    }

    private void EnsureConflictsScanned()
    {
        if (!_conflictsScanned)
        {
            RescanConflicts();
        }
    }

    private void RescanConflicts()
    {
        _allConflicts = HarmonyConflictScanner.ScanActiveConflicts();
        _conflictsScanned = true;
        _conflictsRevision++;
    }

    private void EnsureErrorsBaseCache(long nowTicks)
    {
        var version = ErrorStore.Version;
        var muteVersion = MuteRegistry.Version;
        var filterKey = $"{_showWarnings}|{_spamOnly}|{_showMuted}|{(int)_confidenceFilter}|{_searchQuery}";
        var nowRealtime = Time.realtimeSinceStartup;
        var spamTickDue = (_spamOnly || _cachedHadActiveSpam) && nowRealtime >= _nextSpamRefreshTime;

        if (version == _baseVersion &&
            muteVersion == _baseMuteVersion &&
            string.Equals(filterKey, _baseFilterKey, StringComparison.Ordinal) &&
            !spamTickDue)
        {
            return;
        }

        var allItems = ErrorStore.GetSnapshot();
        var totalErrors = 0;
        var totalWarnings = 0;
        var hadSpam = false;

        for (var i = 0; i < allItems.Count; i++)
        {
            var e = allItems[i];
            if (e.Severity == ErrorSeverity.Error)
            {
                totalErrors++;
            }
            else if (e.Severity == ErrorSeverity.Warning)
            {
                totalWarnings++;
            }

            if (!hadSpam && e.IsActiveSpam(nowTicks))
            {
                hadSpam = true;
            }
        }

        _cachedVisibleErrors = ApplyBaseFilters(allItems, nowTicks, out var mutedCount);
        _cachedModGroups = BuildModGroups(_cachedVisibleErrors);
        _cachedTotalErrors = totalErrors;
        _cachedTotalWarnings = totalWarnings;
        _cachedMutedCount = mutedCount;
        _cachedHadActiveSpam = hadSpam;
        _baseVersion = version;
        _baseMuteVersion = muteVersion;
        _baseFilterKey = filterKey;
        _nextSpamRefreshTime = nowRealtime + SpamRefreshIntervalSeconds;
        _baseCacheRevision++;
    }

    private void EnsureConflictsBaseCache()
    {
        if (_conflictsBaseRev == _conflictsRevision &&
            string.Equals(_conflictsBaseQuery, _searchQuery, StringComparison.Ordinal))
        {
            return;
        }

        _cachedVisibleConflicts = ApplyConflictFilters();
        _cachedConflictModGroups = BuildConflictModGroups(_cachedVisibleConflicts);
        _conflictsBaseRev = _conflictsRevision;
        _conflictsBaseQuery = _searchQuery;
        _conflictsFilteredRevision++;
    }

    private List<CapturedError> ApplyBaseFilters(List<CapturedError> allItems, long nowTicks, out int mutedCount)
    {
        mutedCount = 0;
        var results = new List<CapturedError>(allItems.Count);
        var trimmed = _searchQuery.Trim();

        for (var i = 0; i < allItems.Count; i++)
        {
            var e = allItems[i];
            var isMuted = MuteRegistry.IsMuted(e);
            if (isMuted)
            {
                mutedCount++;
                if (!_showMuted)
                {
                    continue;
                }
            }

            if (!_showWarnings && e.Severity != ErrorSeverity.Error)
            {
                continue;
            }

            if (_spamOnly && !e.IsActiveSpam(nowTicks))
            {
                continue;
            }

            if (_confidenceFilter == ConfidenceFilter.HighOnly && e.Confidence != BlameConfidence.High)
            {
                continue;
            }

            if (_confidenceFilter == ConfidenceFilter.MedOrHigh && e.Confidence < BlameConfidence.Medium)
            {
                continue;
            }

            if (trimmed.Length > 0 &&
                !e.Message.ContainsIgnoreCase(trimmed) &&
                !e.BlamedModName.ContainsIgnoreCase(trimmed) &&
                !e.BlamedPackageId.ContainsIgnoreCase(trimmed) &&
                !e.SourceFile.ContainsIgnoreCase(trimmed) &&
                !e.SourceXPath.ContainsIgnoreCase(trimmed) &&
                !e.BlameReason.ContainsIgnoreCase(trimmed))
            {
                continue;
            }

            results.Add(e);
        }

        return results;
    }

    private List<HarmonyConflictInfo> ApplyConflictFilters()
    {
        var trimmed = _searchQuery.Trim();
        var results = new List<HarmonyConflictInfo>(_allConflicts.Count);

        for (var i = 0; i < _allConflicts.Count; i++)
        {
            var c = _allConflicts[i];
            if (trimmed.Length > 0)
            {
                var matches =
                    c.TargetMethod.ContainsIgnoreCase(trimmed) ||
                    c.DistinctModIds.Any(id => id.ContainsIgnoreCase(trimmed)) ||
                    c.Patches.Any(p => p.ModName.ContainsIgnoreCase(trimmed) || p.PatchKind.ContainsIgnoreCase(trimmed));
                if (!matches)
                {
                    continue;
                }
            }

            results.Add(c);
        }

        return results;
    }

    private void DrawHeader(Rect rect, int totalErrors, int totalWarnings, List<CapturedError> visibleErrors)
    {
        Text.Font = GameFont.Medium;
        Text.Anchor = TextAnchor.MiddleLeft;
        var titleRect = new Rect(rect.x, rect.y, Math.Max(220f, rect.width - 430f), rect.height);
        Widgets.Label(titleRect, $"RimErrorChecker — {totalErrors} errors, {totalWarnings} warnings");

        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.MiddleLeft;

        var cursorX = rect.xMax - 36f;

        var clearRect = new Rect(cursorX - 68f, rect.y + 3f, 68f, 26f);
        cursorX = clearRect.x - 8f;
        if (Widgets.ButtonText(clearRect, "Clear"))
        {
            ErrorStore.Clear();
            ErrorHudOverlay.ResetDismiss();
            _selectedModId = null;
            _expandedKeys.Clear();
            _expandedRevision++;
        }

        var saveRect = new Rect(cursorX - 82f, rect.y + 3f, 82f, 26f);
        cursorX = saveRect.x - 8f;
        if (Widgets.ButtonText(saveRect, "Save .md"))
        {
            var md = BuildActiveMarkdownReport(visibleErrors);
            if (ReportExporter.TrySaveReport(md, out var savedPath, out var err))
            {
                Messages.Message($"Saved report: {savedPath}", MessageTypeDefOf.TaskCompletion, false);
            }
            else
            {
                Messages.Message($"Could not save report: {err}", MessageTypeDefOf.RejectInput, false);
            }
        }

        var copyRect = new Rect(cursorX - 104f, rect.y + 3f, 104f, 26f);
        cursorX = copyRect.x - 8f;
        if (Widgets.ButtonText(copyRect, "Copy Report"))
        {
            GUIUtility.systemCopyBuffer = BuildActiveMarkdownReport(visibleErrors);
            Messages.Message("RimErrorChecker report copied to clipboard.", MessageTypeDefOf.TaskCompletion, false);
        }

        var reanalyzeRect = new Rect(cursorX - 92f, rect.y + 3f, 92f, 26f);
        if (Widgets.ButtonText(reanalyzeRect, "Re-analyze"))
        {
            ErrorStore.BackfillExistingMessages();
            ErrorStore.ReanalyzeAll();
            if (_conflictsScanned)
            {
                RescanConflicts();
            }
        }
    }

    private string BuildActiveMarkdownReport(List<CapturedError> visibleErrors)
    {
        if (_activeTab == ActiveTab.Errors)
        {
            return BuildMarkdownReport(visibleErrors);
        }

        EnsureConflictsScanned();
        EnsureConflictsBaseCache();
        return BuildConflictsMarkdownReport(_cachedVisibleConflicts);
    }

    private void DrawTabBar(Rect rect)
    {
        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.MiddleCenter;

        var errorsRect = new Rect(rect.x, rect.y, 170f, rect.height);
        var conflictsLabel = _conflictsScanned
            ? $"Harmony Conflicts ({_allConflicts.Count})"
            : "Harmony Conflicts";
        var conflictsRect = new Rect(errorsRect.xMax + 8f, rect.y, 200f, rect.height);

        DrawTabButton(errorsRect, "Errors & Warnings", _activeTab == ActiveTab.Errors, () => _activeTab = ActiveTab.Errors);
        DrawTabButton(conflictsRect, conflictsLabel, _activeTab == ActiveTab.Conflicts, () =>
        {
            _activeTab = ActiveTab.Conflicts;
            EnsureConflictsScanned();
        });
    }

    private static void DrawTabButton(Rect rect, string label, bool active, Action onClick)
    {
        if (active)
        {
            Widgets.DrawBoxSolidWithOutline(rect, new Color(0.24f, 0.28f, 0.34f, 0.95f), SourceColor);
        }
        else
        {
            Widgets.DrawBoxSolidWithOutline(rect, CardBgColor, CardBorderColor);
            Widgets.DrawHighlightIfMouseover(rect);
        }

        GUI.color = active ? Color.white : MutedColor;
        Widgets.Label(rect, label);
        GUI.color = Color.white;

        if (Widgets.ButtonInvisible(rect))
        {
            onClick();
        }
    }

    private void DrawErrorFilterBar(Rect rect, int mutedCount)
    {
        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.MiddleLeft;

        // Right-align controls inward so resizing narrower never clips checkboxes.
        var cursorX = rect.xMax;

        const float mutedWidth = 104f;
        var mutedRect = new Rect(cursorX - mutedWidth, rect.y + 2f, mutedWidth, rect.height - 4f);
        Widgets.CheckboxLabeled(mutedRect, $"Muted ({mutedCount})", ref _showMuted);
        cursorX = mutedRect.x - 8f;

        const float spamWidth = 72f;
        var spamRect = new Rect(cursorX - spamWidth, rect.y + 2f, spamWidth, rect.height - 4f);
        Widgets.CheckboxLabeled(spamRect, "Spam", ref _spamOnly);
        cursorX = spamRect.x - 8f;

        const float warnWidth = 94f;
        var warnRect = new Rect(cursorX - warnWidth, rect.y + 2f, warnWidth, rect.height - 4f);
        Widgets.CheckboxLabeled(warnRect, "Warnings", ref _showWarnings);
        cursorX = warnRect.x - 8f;

        var confLabel = _confidenceFilter switch
        {
            ConfidenceFilter.HighOnly => "Conf: High",
            ConfidenceFilter.MedOrHigh => "Conf: Med+",
            _ => "Conf: All"
        };
        const float confWidth = 108f;
        var confRect = new Rect(cursorX - confWidth, rect.y + 1f, confWidth, rect.height - 2f);
        if (Widgets.ButtonText(confRect, confLabel))
        {
            _confidenceFilter = (ConfidenceFilter)(((int)_confidenceFilter + 1) % 3);
            _rightScroll = Vector2.zero;
        }
        cursorX = confRect.x - 10f;

        var searchLabelRect = new Rect(rect.x, rect.y, 52f, rect.height);
        Widgets.Label(searchLabelRect, "Search:");

        var searchX = searchLabelRect.xMax + 4f;
        var searchWidth = Math.Max(60f, cursorX - searchX);
        var searchRect = new Rect(searchX, rect.y + 2f, searchWidth, rect.height - 4f);
        _searchQuery = Widgets.TextField(searchRect, _searchQuery);
    }

    private void DrawConflictFilterBar(Rect rect)
    {
        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.MiddleLeft;

        var searchLabelRect = new Rect(rect.x, rect.y, 52f, rect.height);
        Widgets.Label(searchLabelRect, "Search:");

        var searchWidth = Math.Max(140f, rect.width - 170f);
        var searchRect = new Rect(searchLabelRect.xMax + 4f, rect.y + 2f, searchWidth, rect.height - 4f);
        _searchQuery = Widgets.TextField(searchRect, _searchQuery);

        var rescanRect = new Rect(rect.xMax - 102f, rect.y + 1f, 102f, rect.height - 2f);
        if (Widgets.ButtonText(rescanRect, "Rescan"))
        {
            RescanConflicts();
        }
    }

    private void DrawErrorsBody(Rect leftRect, Rect rightRect, List<CapturedError> visibleItems, List<ModGroupSummary> groups, long nowTicks)
    {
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

        DrawRightPane(listRect, visibleItems, nowTicks);
    }

    private void DrawSelectedModBar(Rect rect, ModGroupSummary group)
    {
        Widgets.DrawBoxSolidWithOutline(rect, CardBgColor, CardBorderColor);
        var inner = rect.ContractedBy(8f, 4f);

        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.MiddleLeft;
        Text.WordWrap = false;

        var hasFolder = group.HasFolder;
        var btnsWidth = hasFolder ? 364f : 236f;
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
        cursorX = copyIdRect.x - 6f;
        if (Widgets.ButtonText(copyIdRect, "Copy PackageId"))
        {
            GUIUtility.systemCopyBuffer = group.PackageId;
            Messages.Message($"Copied '{group.PackageId}' for RimSort.", MessageTypeDefOf.TaskCompletion, false);
        }

        var modMuted = MuteRegistry.IsModMuted(group.PackageId);
        var muteBtnRect = new Rect(cursorX - 102f, inner.y, 102f, inner.height);
        if (Widgets.ButtonText(muteBtnRect, modMuted ? "Unmute Mod" : "Mute Mod"))
        {
            MuteRegistry.ToggleModMute(group.PackageId);
            RimErrorCheckerMod.Settings.Write();
            ErrorHudOverlay.ResetDismiss();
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
            DrawModRow(allRect, "All Mods", "Show every filtered entry", totalVisible, -1, _selectedModId == null, false);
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
                var muted = MuteRegistry.IsModMuted(group.PackageId);
                DrawModRow(rowRect, group.ModName, group.PackageId, group.Errors, group.Warnings, selected, muted);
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

    private static void DrawModRow(Rect rect, string title, string subtitle, int errors, int warnings, bool selected, bool muted)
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

        GUI.color = muted ? MutedColor : Color.white;
        var displayTitle = muted ? $"[M] {title}" : title;
        Widgets.LabelEllipses(new Rect(padded.x, padded.y, Math.Max(20f, padded.width - countWidth), 22f), displayTitle);

        Text.Font = GameFont.Tiny;
        Text.Anchor = TextAnchor.UpperRight;
        GUI.color = warnings >= 0 && errors > 0 && !muted ? ErrorColor : MutedColor;
        Widgets.Label(new Rect(padded.xMax - countWidth, padded.y + 2f, countWidth, 20f), countText);

        Text.Anchor = TextAnchor.LowerLeft;
        GUI.color = MutedColor;
        Widgets.LabelEllipses(new Rect(padded.x, padded.yMax - 18f, padded.width, 18f), subtitle);

        GUI.color = Color.white;
        Text.WordWrap = true;
    }

    private void DrawRightPane(Rect outRect, List<CapturedError> visibleItems, long nowTicks)
    {
        var viewWidth = Math.Max(120f, outRect.width - ScrollbarReserve);
        const float cardPad = 10f;
        var contentWidth = Math.Max(80f, viewWidth - cardPad * 2f);

        if (_baseCacheRevision != _cachedLayoutBaseRev ||
            !string.Equals(_selectedModId, _cachedLayoutModId, StringComparison.OrdinalIgnoreCase) ||
            Math.Abs(viewWidth - _cachedViewWidth) > 0.5f ||
            _expandedRevision != _cachedExpandedRev)
        {
            RebuildLayoutCache(visibleItems, contentWidth, cardPad, viewWidth, nowTicks);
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

                DrawErrorCard(new Rect(0f, cardTop, viewWidth, cardHeight), _cachedFiltered[i], cardPad, nowTicks);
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
        long nowTicks)
    {
        var filtered = _selectedModId == null
            ? visibleItems
            : visibleItems.Where(e => string.Equals(e.BlamedPackageId, _selectedModId, StringComparison.OrdinalIgnoreCase)).ToList();

        filtered = filtered
            .OrderByDescending(e => e.IsActiveSpam(nowTicks))
            .ThenByDescending(e => e.Severity == ErrorSeverity.Error)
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
        _cachedLayoutBaseRev = _baseCacheRevision;
        _cachedLayoutModId = _selectedModId;
        _cachedViewWidth = viewWidth;
        _cachedExpandedRev = _expandedRevision;
    }

    private float MeasureCardHeight(CapturedError entry, float contentWidth, float pad)
    {
        Text.WordWrap = true;

        var h = pad;
        h += 24f;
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

    private void DrawErrorCard(Rect cardRect, CapturedError entry, float pad, long nowTicks)
    {
        var activeRate = entry.GetActiveRate(nowTicks);
        var isSpam = activeRate >= CapturedError.ActiveSpamThreshold;
        var isMuted = MuteRegistry.IsMuted(entry);

        Widgets.DrawBoxSolidWithOutline(cardRect, CardBgColor, isSpam ? SpamColor : CardBorderColor);

        var x = cardRect.x + pad;
        var y = cardRect.y + pad;
        var w = cardRect.width - pad * 2f;

        var isError = entry.Severity == ErrorSeverity.Error;
        var tag = isError ? "[ERROR]" : "[WARN]";
        var tagColor = isMuted ? MutedColor : (isError ? ErrorColor : WarningColor);

        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.MiddleLeft;
        Text.WordWrap = false;

        const float rightBtnSpace = 224f;
        var headerTextRect = new Rect(x, y, Math.Max(40f, w - rightBtnSpace), 22f);
        GUI.color = tagColor;
        const float tagWidth = 62f;
        Widgets.Label(new Rect(headerTextRect.x, headerTextRect.y, tagWidth, 22f), tag);

        var cursorTitleX = headerTextRect.x + tagWidth;
        if (isSpam)
        {
            const float spamWidth = 92f;
            GUI.color = SpamColor;
            Widgets.Label(new Rect(cursorTitleX, headerTextRect.y, spamWidth, 22f), $"[SPAM {Mathf.RoundToInt(activeRate)}/s]");
            cursorTitleX += spamWidth + 4f;
        }

        GUI.color = isMuted ? MutedColor : Color.white;
        var countPrefix = entry.Count > 1 ? $"x{entry.Count}  " : string.Empty;
        var mutedSuffix = isMuted ? " [MUTED]" : string.Empty;
        Widgets.LabelEllipses(
            new Rect(cursorTitleX, headerTextRect.y, Math.Max(20f, headerTextRect.xMax - cursorTitleX), 22f),
            $"{countPrefix}{entry.BlamedModName} ({entry.BlamedPackageId}){mutedSuffix}");

        var traceExpanded = _expandedKeys.Contains(entry.Key);
        var hasTrace = !string.IsNullOrWhiteSpace(entry.StackTrace);

        var copyBtnRect = new Rect(cardRect.xMax - pad - 58f, y, 58f, 22f);
        if (Widgets.ButtonText(copyBtnRect, "Copy"))
        {
            GUIUtility.systemCopyBuffer = BuildSingleErrorReport(entry, nowTicks);
            Messages.Message("Error entry copied to clipboard.", MessageTypeDefOf.TaskCompletion, false);
        }

        var errorMuted = MuteRegistry.IsErrorMuted(entry.Key);
        var muteBtnRect = new Rect(copyBtnRect.x - 74f, y, 68f, 22f);
        if (Widgets.ButtonText(muteBtnRect, errorMuted ? "Unmute" : "Mute"))
        {
            MuteRegistry.ToggleErrorMute(entry.Key);
            RimErrorCheckerMod.Settings.Write();
            ErrorHudOverlay.ResetDismiss();
        }

        if (hasTrace)
        {
            var traceBtnRect = new Rect(muteBtnRect.x - 68f, y, 62f, 22f);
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
        GUI.color = isMuted ? MutedColor : Color.white;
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

    private void DrawConflictsBody(Rect leftRect, Rect rightRect, List<HarmonyConflictInfo> visibleConflicts, List<ConflictModSummary> modGroups)
    {
        if (_selectedConflictModId != null &&
            modGroups.All(g => !string.Equals(g.PackageId, _selectedConflictModId, StringComparison.OrdinalIgnoreCase)))
        {
            _selectedConflictModId = null;
        }

        DrawConflictLeftPane(leftRect, modGroups, visibleConflicts.Count);
        DrawConflictRightPane(rightRect, visibleConflicts);
    }

    private void DrawConflictLeftPane(Rect outRect, List<ConflictModSummary> groups, int totalVisible)
    {
        Widgets.DrawMenuSection(outRect);
        var inner = outRect.ContractedBy(4f);

        const float rowHeight = 46f;
        const float rowGap = 4f;
        var totalRows = 1 + groups.Count;
        var viewHeight = Math.Max(inner.height, totalRows * (rowHeight + rowGap));
        var viewRect = new Rect(0f, 0f, Math.Max(10f, inner.width - ScrollbarReserve), viewHeight);

        Widgets.BeginScrollView(inner, ref _conflictLeftScroll, viewRect);
        try
        {
            var y = 0f;
            var allRect = new Rect(0f, y, viewRect.width, rowHeight);
            DrawConflictModRow(allRect, "All Mods", "Every multi-mod patched method", totalVisible, -1, _selectedConflictModId == null);
            if (Widgets.ButtonInvisible(allRect))
            {
                _selectedConflictModId = null;
                _conflictRightScroll = Vector2.zero;
            }
            y += rowHeight + rowGap;

            foreach (var group in groups)
            {
                var rowRect = new Rect(0f, y, viewRect.width, rowHeight);
                var selected = string.Equals(_selectedConflictModId, group.PackageId, StringComparison.OrdinalIgnoreCase);
                DrawConflictModRow(rowRect, group.ModName, group.PackageId, group.Count, group.HighCount, selected);
                if (Widgets.ButtonInvisible(rowRect))
                {
                    _selectedConflictModId = group.PackageId;
                    _conflictRightScroll = Vector2.zero;
                }
                y += rowHeight + rowGap;
            }
        }
        finally
        {
            Widgets.EndScrollView();
        }
    }

    private static void DrawConflictModRow(Rect rect, string title, string subtitle, int count, int highCount, bool selected)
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
        const float countWidth = 78f;
        Widgets.LabelEllipses(new Rect(padded.x, padded.y, Math.Max(20f, padded.width - countWidth), 22f), title);

        Text.Font = GameFont.Tiny;
        Text.Anchor = TextAnchor.UpperRight;
        GUI.color = highCount > 0 ? ErrorColor : MutedColor;
        var countText = highCount >= 0 ? $"{count} (H:{highCount})" : $"({count})";
        Widgets.Label(new Rect(padded.xMax - countWidth, padded.y + 2f, countWidth, 20f), countText);

        Text.Anchor = TextAnchor.LowerLeft;
        GUI.color = MutedColor;
        Widgets.LabelEllipses(new Rect(padded.x, padded.yMax - 18f, padded.width, 18f), subtitle);

        GUI.color = Color.white;
        Text.WordWrap = true;
    }

    private void DrawConflictRightPane(Rect outRect, List<HarmonyConflictInfo> visibleConflicts)
    {
        var viewWidth = Math.Max(120f, outRect.width - ScrollbarReserve);
        const float cardPad = 10f;
        var contentWidth = Math.Max(80f, viewWidth - cardPad * 2f);

        if (_conflictsFilteredRevision != _cachedConflictLayoutRev ||
            !string.Equals(_selectedConflictModId, _cachedConflictLayoutModId, StringComparison.OrdinalIgnoreCase) ||
            Math.Abs(viewWidth - _cachedConflictViewWidth) > 0.5f)
        {
            var filtered = _selectedConflictModId == null
                ? visibleConflicts
                : visibleConflicts.Where(c => c.DistinctModIds.Any(id => string.Equals(id, _selectedConflictModId, StringComparison.OrdinalIgnoreCase))).ToList();

            var heights = new float[filtered.Count];
            var offsets = new float[filtered.Count];
            var y = 0f;

            for (var i = 0; i < filtered.Count; i++)
            {
                offsets[i] = y;
                var h = MeasureConflictCardHeight(filtered[i], contentWidth, cardPad);
                heights[i] = h;
                y += h + CardGap;
            }

            _cachedConflictsFiltered = filtered;
            _cachedConflictHeights = heights;
            _cachedConflictOffsets = offsets;
            _cachedConflictTotalHeight = y;
            _cachedConflictLayoutRev = _conflictsFilteredRevision;
            _cachedConflictLayoutModId = _selectedConflictModId;
            _cachedConflictViewWidth = viewWidth;
        }

        if (_cachedConflictsFiltered.Count == 0)
        {
            Widgets.DrawMenuSection(outRect);
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color = MutedColor;
            Widgets.Label(outRect, "No multi-mod Harmony patch overlaps found.");
            GUI.color = Color.white;
            return;
        }

        var viewRect = new Rect(0f, 0f, viewWidth, Math.Max(outRect.height, _cachedConflictTotalHeight));
        Widgets.BeginScrollView(outRect, ref _conflictRightScroll, viewRect);
        try
        {
            var visibleTop = _conflictRightScroll.y;
            var visibleBottom = visibleTop + outRect.height;

            for (var i = 0; i < _cachedConflictsFiltered.Count; i++)
            {
                var cardTop = _cachedConflictOffsets[i];
                var cardHeight = _cachedConflictHeights[i];
                if (cardTop + cardHeight < visibleTop)
                {
                    continue;
                }

                if (cardTop > visibleBottom)
                {
                    break;
                }

                DrawConflictCard(new Rect(0f, cardTop, viewWidth, cardHeight), _cachedConflictsFiltered[i], cardPad);
            }
        }
        finally
        {
            Widgets.EndScrollView();
        }
    }

    private static float MeasureConflictCardHeight(HarmonyConflictInfo conflict, float contentWidth, float pad)
    {
        Text.WordWrap = true;
        var h = pad + 24f + 4f;
        Text.Font = GameFont.Tiny;
        foreach (var p in conflict.Patches)
        {
            var line = $"• [{p.PatchKind}] {p.ModName} ({p.PackageId}) — {p.PatchMethodName} (priority {p.Priority})";
            h += Text.CalcHeight(line, contentWidth - 8f) + 2f;
        }

        return h + pad;
    }

    private static void DrawConflictCard(Rect cardRect, HarmonyConflictInfo conflict, float pad)
    {
        Widgets.DrawBoxSolidWithOutline(cardRect, CardBgColor, CardBorderColor);

        var x = cardRect.x + pad;
        var y = cardRect.y + pad;
        var w = cardRect.width - pad * 2f;

        var (badge, color) = conflict.Risk switch
        {
            HarmonyConflictRisk.High => ("[HIGH]", ErrorColor),
            HarmonyConflictRisk.Medium => ("[MED]", WarningColor),
            _ => ("[LOW]", LowRiskColor)
        };

        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.MiddleLeft;
        Text.WordWrap = false;

        GUI.color = color;
        const float badgeWidth = 56f;
        Widgets.Label(new Rect(x, y, badgeWidth, 22f), badge);

        GUI.color = Color.white;
        Widgets.LabelEllipses(new Rect(x + badgeWidth, y, Math.Max(40f, w - badgeWidth - 68f), 22f), conflict.TargetMethod);

        var copyRect = new Rect(cardRect.xMax - pad - 58f, y, 58f, 22f);
        if (Widgets.ButtonText(copyRect, "Copy"))
        {
            var sb = new StringBuilder();
            AppendConflict(sb, conflict);
            GUIUtility.systemCopyBuffer = sb.ToString();
            Messages.Message("Harmony conflict entry copied to clipboard.", MessageTypeDefOf.TaskCompletion, false);
        }

        y += 28f;
        Text.Font = GameFont.Tiny;
        Text.WordWrap = true;
        Text.Anchor = TextAnchor.UpperLeft;
        GUI.color = MutedColor;

        foreach (var p in conflict.Patches)
        {
            var line = $"• [{p.PatchKind}] {p.ModName} ({p.PackageId}) — {p.PatchMethodName} (priority {p.Priority})";
            var lh = Text.CalcHeight(line, w - 8f);
            Widgets.Label(new Rect(x + 8f, y, w - 8f, lh), line);
            y += lh + 2f;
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
                    HasFolder = !string.IsNullOrEmpty(first.BlamedModRootDir) && Directory.Exists(first.BlamedModRootDir),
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

    private static List<ConflictModSummary> BuildConflictModGroups(List<HarmonyConflictInfo> conflicts)
    {
        var map = new Dictionary<string, ConflictModSummary>(StringComparer.OrdinalIgnoreCase);

        foreach (var c in conflicts)
        {
            foreach (var modId in c.DistinctModIds)
            {
                if (!map.TryGetValue(modId, out var summary))
                {
                    var sample = c.Patches.FirstOrDefault(p => string.Equals(p.PackageId, modId, StringComparison.OrdinalIgnoreCase));
                    summary = new ConflictModSummary
                    {
                        PackageId = modId,
                        ModName = sample?.ModName ?? modId
                    };
                    map[modId] = summary;
                }

                summary.Count++;
                if (c.Risk == HarmonyConflictRisk.High)
                {
                    summary.HighCount++;
                }
            }
        }

        return map.Values
            .OrderByDescending(g => g.HighCount)
            .ThenByDescending(g => g.Count)
            .ThenBy(g => g.ModName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string BuildMarkdownReport(List<CapturedError> items)
    {
        var nowTicks = DateTime.UtcNow.Ticks;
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
                AppendEntry(sb, entry, nowTicks);
            }
        }

        return sb.ToString();
    }

    private static string BuildSingleErrorReport(CapturedError entry, long nowTicks)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"### {entry.BlamedModName} (`{entry.BlamedPackageId}`)");
        AppendEntry(sb, entry, nowTicks);
        return sb.ToString();
    }

    private static void AppendEntry(StringBuilder sb, CapturedError entry, long nowTicks)
    {
        var sev = entry.Severity == ErrorSeverity.Error ? "ERROR" : "WARN";
        var activeRate = entry.GetActiveRate(nowTicks);
        var rateNote = activeRate >= CapturedError.ActiveSpamThreshold
            ? $" [SPAM {Mathf.RoundToInt(activeRate)}/s]"
            : (entry.PeakHitsPerSecond >= CapturedError.ActiveSpamThreshold
                ? $" [peak {Mathf.RoundToInt(entry.PeakHitsPerSecond)}/s]"
                : string.Empty);

        sb.AppendLine($"- **[{sev}]** (x{entry.Count}){rateNote} — {entry.Message}");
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

    private static string BuildConflictsMarkdownReport(List<HarmonyConflictInfo> conflicts)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# RimErrorChecker Harmony Conflicts Report");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Total multi-mod patched methods: {conflicts.Count}");
        sb.AppendLine();

        foreach (var c in conflicts)
        {
            AppendConflict(sb, c);
        }

        return sb.ToString();
    }

    private static void AppendConflict(StringBuilder sb, HarmonyConflictInfo conflict)
    {
        sb.AppendLine($"- **[{conflict.Risk.ToString().ToUpperInvariant()}]** `{conflict.TargetMethod}` ({conflict.DistinctModIds.Count} mods)");
        foreach (var p in conflict.Patches)
        {
            sb.AppendLine($"  - `[{p.PatchKind}]` {p.ModName} (`{p.PackageId}`) — `{p.PatchMethodName}` (priority `{p.Priority}`)");
        }

        sb.AppendLine();
    }
}
