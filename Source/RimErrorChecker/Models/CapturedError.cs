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
    public string Key { get; set; } = string.Empty;
    public ErrorSeverity Severity { get; set; }
    public string Message { get; set; } = string.Empty;
    public string StackTrace { get; set; } = string.Empty;

    public DateTime FirstSeenUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
    public int Count { get; set; } = 1;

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
}
