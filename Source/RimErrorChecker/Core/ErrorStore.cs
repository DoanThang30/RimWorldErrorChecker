using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RimErrorChecker.Models;
using Verse;

namespace RimErrorChecker.Core;

public static class ErrorStore
{
    internal const int MaxUniqueEntries = 5000;
    internal const int MaxTracesPerSecond = 20;
    private const string SelfLogPrefix = "[RimErrorChecker]";

    private static readonly object Sync = new();
    private static readonly List<CapturedError> Entries = new();
    private static readonly Dictionary<string, CapturedError> ByKey = new(StringComparer.Ordinal);

    private static int _version;
    private static int _droppedUniqueCount;
    private static long _traceWindowStartTicks;
    private static int _tracesInWindow;

    public static int DroppedUniqueCount
    {
        get
        {
            lock (Sync)
            {
                return _droppedUniqueCount;
            }
        }
    }

    public static int Version
    {
        get
        {
            lock (Sync)
            {
                return _version;
            }
        }
    }

    public static int ErrorCount
    {
        get
        {
            lock (Sync)
            {
                var count = 0;
                for (var i = 0; i < Entries.Count; i++)
                {
                    if (Entries[i].Severity == ErrorSeverity.Error)
                    {
                        count++;
                    }
                }
                return count;
            }
        }
    }

    public static int WarningCount
    {
        get
        {
            lock (Sync)
            {
                var count = 0;
                for (var i = 0; i < Entries.Count; i++)
                {
                    if (Entries[i].Severity == ErrorSeverity.Warning)
                    {
                        count++;
                    }
                }
                return count;
            }
        }
    }

    public static int TotalCount
    {
        get
        {
            lock (Sync)
            {
                return Entries.Count;
            }
        }
    }

    public static bool TryRecordRepeat(ErrorSeverity severity, string? message)
    {
        return TryRecordRepeatAt(severity, message, DateTime.UtcNow.Ticks);
    }

    internal static bool TryRecordRepeatAt(ErrorSeverity severity, string? message, long nowUtcTicks)
    {
        if (string.IsNullOrWhiteSpace(message) || message!.StartsWith(SelfLogPrefix, StringComparison.Ordinal))
        {
            return true;
        }

        var key = BuildKey(severity, message);
        lock (Sync)
        {
            if (ByKey.TryGetValue(key, out var existing))
            {
                existing.Count++;
                existing.LastSeenUtc = DateTime.UtcNow;
                existing.RecordHit(nowUtcTicks, 1);
                _version++;
                return true;
            }
        }

        return false;
    }

    public static void GetLiveSummary(
        out int unmutedErrors,
        out int unmutedWarnings,
        out bool hasActiveSpam,
        bool includeWarningsInSpam = false)
    {
        GetLiveSummaryAt(DateTime.UtcNow.Ticks, out unmutedErrors, out unmutedWarnings, out hasActiveSpam, includeWarningsInSpam);
    }

    internal static void GetLiveSummaryAt(
        long nowUtcTicks,
        out int unmutedErrors,
        out int unmutedWarnings,
        out bool hasActiveSpam,
        bool includeWarningsInSpam = false)
    {
        unmutedErrors = 0;
        unmutedWarnings = 0;
        hasActiveSpam = false;

        lock (Sync)
        {
            for (var i = 0; i < Entries.Count; i++)
            {
                var entry = Entries[i];
                if (MuteRegistry.IsMuted(entry))
                {
                    continue;
                }

                if (entry.Severity == ErrorSeverity.Error)
                {
                    unmutedErrors++;
                }
                else if (entry.Severity == ErrorSeverity.Warning)
                {
                    unmutedWarnings++;
                }

                if (!hasActiveSpam &&
                    (entry.Severity == ErrorSeverity.Error || includeWarningsInSpam) &&
                    entry.IsActiveSpam(nowUtcTicks))
                {
                    hasActiveSpam = true;
                }
            }
        }
    }

    internal static bool TryConsumeTraceBudget(long nowUtcTicks)
    {
        lock (Sync)
        {
            if (_traceWindowStartTicks == 0 || nowUtcTicks - _traceWindowStartTicks >= TimeSpan.TicksPerSecond || nowUtcTicks < _traceWindowStartTicks)
            {
                _traceWindowStartTicks = nowUtcTicks;
                _tracesInWindow = 1;
                return true;
            }

            if (_tracesInWindow >= MaxTracesPerSecond)
            {
                return false;
            }

            _tracesInWindow++;
            return true;
        }
    }

    internal static void ResetTraceBudgetForTests()
    {
        lock (Sync)
        {
            _traceWindowStartTicks = 0;
            _tracesInWindow = 0;
        }
    }

    internal static void RecordCore(
        ErrorSeverity severity,
        string? message,
        string? existingStackTrace,
        StackTrace? liveTrace,
        int initialCount,
        bool isBackfill,
        bool traceThrottled,
        string? sourceFile,
        string? sourceXPath,
        Action<CapturedError>? attributeAction,
        long? nowUtcTicks = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        if (message!.StartsWith(SelfLogPrefix, StringComparison.Ordinal))
        {
            return;
        }

        var countToAdd = Math.Max(1, initialCount);
        var hitTicks = nowUtcTicks ?? DateTime.UtcNow.Ticks;
        var key = BuildKey(severity, message);

        lock (Sync)
        {
            if (ByKey.TryGetValue(key, out var existing))
            {
                if (isBackfill)
                {
                    if (countToAdd > existing.Count)
                    {
                        existing.Count = countToAdd;
                        _version++;
                    }
                }
                else
                {
                    existing.Count += countToAdd;
                    existing.LastSeenUtc = DateTime.UtcNow;
                    existing.RecordHit(hitTicks, countToAdd);
                    _version++;
                }

                if (string.IsNullOrEmpty(existing.SourceFile) && !string.IsNullOrEmpty(sourceFile))
                {
                    existing.SourceFile = sourceFile!;
                }

                if (string.IsNullOrEmpty(existing.SourceXPath) && !string.IsNullOrEmpty(sourceXPath))
                {
                    existing.SourceXPath = sourceXPath!;
                }

                return;
            }

            if (Entries.Count >= MaxUniqueEntries)
            {
                if (_droppedUniqueCount == 0)
                {
                    _version++;
                }

                _droppedUniqueCount++;
                return;
            }
        }

        var stackText = !string.IsNullOrWhiteSpace(existingStackTrace)
            ? existingStackTrace!
            : (liveTrace?.ToString() ?? string.Empty);

        var entry = new CapturedError
        {
            Key = key,
            Severity = severity,
            Message = message,
            StackTrace = stackText,
            Count = countToAdd,
            SourceFile = sourceFile ?? string.Empty,
            SourceXPath = sourceXPath ?? string.Empty
        };

        if (!isBackfill)
        {
            entry.RecordHit(hitTicks, countToAdd);
        }

        if (attributeAction != null)
        {
            attributeAction(entry);
        }

        if (traceThrottled && entry.Confidence <= BlameConfidence.Low)
        {
            entry.BlameReason = $"{entry.BlameReason} (Stack trace throttled due to error spam.)".Trim();
        }

        lock (Sync)
        {
            if (ByKey.TryGetValue(key, out var existing))
            {
                if (isBackfill)
                {
                    if (countToAdd > existing.Count)
                    {
                        existing.Count = countToAdd;
                        _version++;
                    }
                }
                else
                {
                    existing.Count += countToAdd;
                    existing.LastSeenUtc = DateTime.UtcNow;
                    existing.RecordHit(hitTicks, countToAdd);
                    _version++;
                }

                return;
            }

            if (Entries.Count >= MaxUniqueEntries)
            {
                if (_droppedUniqueCount == 0)
                {
                    _version++;
                }

                _droppedUniqueCount++;
                return;
            }

            Entries.Add(entry);
            ByKey[key] = entry;
            _version++;
        }
    }

    public static void Record(
        ErrorSeverity severity,
        string? message,
        string? existingStackTrace,
        StackTrace? liveTrace = null,
        int initialCount = 1,
        bool isBackfill = false,
        bool traceThrottled = false,
        ModContentPack? xmlMod = null,
        string? sourceFile = null,
        string? sourceXPath = null)
    {
        RecordCore(
            severity,
            message,
            existingStackTrace,
            liveTrace,
            initialCount,
            isBackfill,
            traceThrottled,
            sourceFile,
            sourceXPath,
            entry =>
            {
                var blamedMod = ModAttribution.Attribute(entry, liveTrace, xmlMod);
                FixAdvisor.PopulateFixes(entry, blamedMod);
            });
    }

    public static void BackfillExistingMessages()
    {
        List<LogMessage> snapshot;
        try
        {
            snapshot = Log.Messages?.ToList() ?? new List<LogMessage>();
        }
        catch
        {
            return;
        }

        foreach (var msg in snapshot)
        {
            if (msg == null)
            {
                continue;
            }

            ErrorSeverity severity;
            if (msg.type == LogMessageType.Error)
            {
                severity = ErrorSeverity.Error;
            }
            else if (msg.type == LogMessageType.Warning)
            {
                severity = ErrorSeverity.Warning;
            }
            else
            {
                continue;
            }

            Record(
                severity,
                msg.text,
                msg.StackTrace,
                liveTrace: null,
                initialCount: Math.Max(1, msg.repeats),
                isBackfill: true);
        }
    }

    public static void ReanalyzeAll()
    {
        ModAttribution.RebuildCaches();

        List<CapturedError> snapshot;
        lock (Sync)
        {
            snapshot = new List<CapturedError>(Entries);
        }

        foreach (var entry in snapshot)
        {
            if (entry.Confidence == BlameConfidence.High)
            {
                var mod = ModAttribution.FindModByPackageId(entry.BlamedPackageId);
                if (mod != null)
                {
                    entry.BlamedModRootDir = mod.RootDir ?? string.Empty;
                    entry.BlamedModLoadOrder = mod.loadOrder;
                }

                FixAdvisor.PopulateFixes(entry, mod);
            }
            else
            {
                var mod = ModAttribution.Attribute(entry, liveTrace: null, xmlMod: null);
                FixAdvisor.PopulateFixes(entry, mod);
            }
        }

        lock (Sync)
        {
            _version++;
        }
    }

    public static void Clear()
    {
        lock (Sync)
        {
            Entries.Clear();
            ByKey.Clear();
            _droppedUniqueCount = 0;
            _version++;
        }
    }

    public static List<CapturedError> GetSnapshot()
    {
        lock (Sync)
        {
            return new List<CapturedError>(Entries);
        }
    }

    private static string BuildKey(ErrorSeverity severity, string message) => $"{(int)severity}|{message}";
}
