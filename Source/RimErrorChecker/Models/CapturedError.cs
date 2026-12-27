using System;
using System.Collections.Generic;

namespace RimErrorChecker.Models;

public enum ErrorSeverity
{
    Warning = 1,
    Error = 2
}

public enum BlameConfidence
{
    Unknown = 0,
    Low = 1,
    Medium = 2,
    High = 3
}

public sealed class CapturedError
{
    private const long WindowTicks = TimeSpan.TicksPerSecond;
    private const long ActiveGraceTicks = TimeSpan.TicksPerSecond * 2;
    public const float ActiveSpamThreshold = 5f;
    public const int MaxSampleVariants = 10;
    private const int MaxTrackedVariants = 1000;

    private readonly object _rateSync = new();
    private readonly object _variantSync = new();
    private HashSet<string>? _seenVariants;
    private List<string>? _sampleVariants;
    private Dictionary<string, int>? _rawMessageCounts;
    private int _uncollapsedCount;

    public string Key { get; set; } = string.Empty;
    public ErrorSeverity Severity { get; set; }
    public string Message { get; set; } = string.Empty;
    public string StackTrace { get; set; } = string.Empty;

    public DateTime FirstSeenUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
    public int Count { get; set; } = 1;

    public long RateWindowStartTicks { get; private set; }
    public int RateWindowHits { get; private set; }
    public long LastHitTicks { get; private set; }
    public float CurrentHitsPerSecond { get; private set; }
    public float PeakHitsPerSecond { get; private set; }

    public string BlamedPackageId { get; set; } = "unknown";
    public string BlamedModName { get; set; } = "Unknown";
    public string BlamedModRootDir { get; set; } = string.Empty;
    public int BlamedModLoadOrder { get; set; } = -1;
    public BlameConfidence Confidence { get; set; } = BlameConfidence.Unknown;
    public string BlameReason { get; set; } = "Not yet attributed.";

    public string SourceFile { get; set; } = string.Empty;
    public string SourceXPath { get; set; } = string.Empty;

    public List<string> ConflictingHarmonyMods { get; set; } = new();
    public List<string> SuggestedFixes { get; set; } = new();

    public string VariantNoun { get; private set; } = string.Empty;
    public int UniqueVariantCount { get; private set; }

    internal int RecordOccurrence(string rawMessage, string? variantLabel, string? variantNoun, int countToAdd, bool isBackfill)
    {
        var amount = Math.Max(1, countToAdd);
        lock (_variantSync)
        {
            if (string.IsNullOrWhiteSpace(variantLabel))
            {
                if (isBackfill)
                {
                    if (amount <= _uncollapsedCount)
                    {
                        return 0;
                    }

                    var delta = amount - _uncollapsedCount;
                    _uncollapsedCount = amount;
                    return delta;
                }

                _uncollapsedCount += amount;
                return amount;
            }

            _seenVariants ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _sampleVariants ??= new List<string>();
            _rawMessageCounts ??= new Dictionary<string, int>(StringComparer.Ordinal);

            if (string.IsNullOrEmpty(VariantNoun) && !string.IsNullOrWhiteSpace(variantNoun))
            {
                VariantNoun = variantNoun!;
            }

            var label = variantLabel!;
            if (_seenVariants.Count < MaxTrackedVariants && _seenVariants.Add(label))
            {
                UniqueVariantCount++;
                if (_sampleVariants.Count < MaxSampleVariants)
                {
                    _sampleVariants.Add(label);
                }
            }

            if (isBackfill)
            {
                if (_rawMessageCounts.TryGetValue(rawMessage, out var prev))
                {
                    if (amount <= prev)
                    {
                        return 0;
                    }

                    _rawMessageCounts[rawMessage] = amount;
                    return amount - prev;
                }

                if (_rawMessageCounts.Count < MaxTrackedVariants)
                {
                    _rawMessageCounts[rawMessage] = amount;
                    return amount;
                }

                // shortcut: backfill stops counting past 1000 distinct raw variants per group; raise cap if RimWorld raises Log.Messages limit
                return 0;
            }

            if (_rawMessageCounts.TryGetValue(rawMessage, out var existing))
            {
                _rawMessageCounts[rawMessage] = existing + amount;
            }
            else if (_rawMessageCounts.Count < MaxTrackedVariants)
            {
                _rawMessageCounts[rawMessage] = amount;
            }

            return amount;
        }
    }

    public string FormatVariantsLine()
    {
        lock (_variantSync)
        {
            if (UniqueVariantCount <= 0 || _sampleVariants == null || _sampleVariants.Count == 0)
            {
                return string.Empty;
            }

            var noun = string.IsNullOrEmpty(VariantNoun) ? "items" : VariantNoun;
            var remaining = UniqueVariantCount - _sampleVariants.Count;
            var remainingSuffix = remaining > 0 ? $" (+{remaining} more)" : string.Empty;
            return $"Affected {noun} ({UniqueVariantCount}): {string.Join(", ", _sampleVariants)}{remainingSuffix}";
        }
    }

    public bool MatchesVariantSearch(string query)
    {
        if (string.IsNullOrEmpty(query))
        {
            return false;
        }

        lock (_variantSync)
        {
            if (_sampleVariants == null)
            {
                return false;
            }

            for (var i = 0; i < _sampleVariants.Count; i++)
            {
                if (_sampleVariants[i].IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public List<string> GetSampleVariantsSnapshot()
    {
        lock (_variantSync)
        {
            return _sampleVariants != null ? new List<string>(_sampleVariants) : new List<string>();
        }
    }

    public void RecordHit(long nowUtcTicks, int hits = 1)
    {
        var amount = Math.Max(1, hits);
        lock (_rateSync)
        {
            if (RateWindowStartTicks == 0 || nowUtcTicks < RateWindowStartTicks)
            {
                RateWindowStartTicks = nowUtcTicks;
                RateWindowHits = amount;
            }
            else if (nowUtcTicks - RateWindowStartTicks >= WindowTicks)
            {
                var elapsedWindows = nowUtcTicks - RateWindowStartTicks;
                if (elapsedWindows >= ActiveGraceTicks)
                {
                    CurrentHitsPerSecond = 0f;
                }
                else
                {
                    CurrentHitsPerSecond = RateWindowHits;
                    if (CurrentHitsPerSecond > PeakHitsPerSecond)
                    {
                        PeakHitsPerSecond = CurrentHitsPerSecond;
                    }
                }

                RateWindowStartTicks = nowUtcTicks;
                RateWindowHits = amount;
            }
            else
            {
                RateWindowHits += amount;
            }

            if (RateWindowHits > PeakHitsPerSecond)
            {
                PeakHitsPerSecond = RateWindowHits;
            }

            LastHitTicks = nowUtcTicks;
        }
    }

    public float GetActiveRate(long nowUtcTicks)
    {
        lock (_rateSync)
        {
            if (LastHitTicks == 0 || nowUtcTicks < LastHitTicks || nowUtcTicks - LastHitTicks > ActiveGraceTicks)
            {
                return 0f;
            }

            var windowElapsed = nowUtcTicks - RateWindowStartTicks;
            if (windowElapsed <= WindowTicks)
            {
                return Math.Max(CurrentHitsPerSecond, RateWindowHits);
            }

            return RateWindowHits;
        }
    }

    public bool IsActiveSpam(long nowUtcTicks) => GetActiveRate(nowUtcTicks) >= ActiveSpamThreshold;
}
