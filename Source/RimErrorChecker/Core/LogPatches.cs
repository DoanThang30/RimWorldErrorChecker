using System;
using System.Diagnostics;
using HarmonyLib;
using RimErrorChecker.Models;
using Verse;

namespace RimErrorChecker.Core;

[HarmonyPatch(typeof(Log))]
public static class LogPatches
{
    [ThreadStatic]
    private static bool _inHandler;

    [HarmonyPatch(nameof(Log.Error), typeof(string))]
    [HarmonyPostfix]
    public static void Error_Postfix(string text)
    {
        CaptureSafe(ErrorSeverity.Error, text);
    }

    [HarmonyPatch(nameof(Log.Warning), typeof(string))]
    [HarmonyPostfix]
    public static void Warning_Postfix(string text)
    {
        CaptureSafe(ErrorSeverity.Warning, text);
    }

    [HarmonyPatch(nameof(Log.Clear))]
    [HarmonyPostfix]
    public static void Clear_Postfix()
    {
        try
        {
            ErrorStore.Clear();
        }
        catch
        {
            // Never disrupt RimWorld logging.
        }
    }

    private static void CaptureSafe(ErrorSeverity severity, string? text)
    {
        if (_inHandler || string.IsNullOrEmpty(text))
        {
            return;
        }

        try
        {
            _inHandler = true;

            // Fast-path: skip StackTrace allocation completely for repeat messages.
            if (ErrorStore.TryRecordRepeat(severity, text))
            {
                return;
            }

            var xml = XmlLoadContext.Current;
            StackTrace? trace = null;
            var traceThrottled = false;

            if (ErrorStore.TryConsumeTraceBudget(DateTime.UtcNow.Ticks))
            {
                trace = new StackTrace(skipFrames: 2, fNeedFileInfo: false);
            }
            else
            {
                traceThrottled = true;
            }

            ErrorStore.Record(
                severity,
                text,
                existingStackTrace: null,
                liveTrace: trace,
                initialCount: 1,
                isBackfill: false,
                traceThrottled: traceThrottled,
                xmlMod: xml.Mod,
                sourceFile: xml.SourceFile,
                sourceXPath: xml.XPath);
        }
        catch
        {
            // Never throw out of a Verse.Log Harmony postfix.
        }
        finally
        {
            _inHandler = false;
        }
    }
}
