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

    private readonly object _rateSync = new();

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

            return CurrentHitsPerSecond;
        }
    }

    public bool IsActiveSpam(long nowUtcTicks) => GetActiveRate(nowUtcTicks) >= ActiveSpamThreshold;
}
