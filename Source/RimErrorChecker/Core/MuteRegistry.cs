using System;
using System.Collections.Generic;
using System.Linq;
using RimErrorChecker.Models;

namespace RimErrorChecker.Core;

public static class MuteRegistry
{
    private static readonly object Sync = new();
    private static readonly HashSet<string> MutedModIds = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> MutedErrorKeys = new(StringComparer.Ordinal);
    private static int _version;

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

    public static int MutedModCount
    {
        get
        {
            lock (Sync)
            {
                return MutedModIds.Count;
            }
        }
    }

    public static int MutedErrorCount
    {
        get
        {
            lock (Sync)
            {
                return MutedErrorKeys.Count;
            }
        }
    }

    public static bool IsModMuted(string? packageId)
    {
        if (string.IsNullOrWhiteSpace(packageId))
        {
            return false;
        }

        lock (Sync)
        {
            return MutedModIds.Contains(packageId!);
        }
    }

    public static bool IsErrorMuted(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        lock (Sync)
        {
            return MutedErrorKeys.Contains(key!);
        }
    }

    public static bool IsMuted(CapturedError? entry)
    {
        if (entry == null)
        {
            return false;
        }

        lock (Sync)
        {
            return (!string.IsNullOrWhiteSpace(entry.Key) && MutedErrorKeys.Contains(entry.Key)) ||
                   (!string.IsNullOrWhiteSpace(entry.BlamedPackageId) && MutedModIds.Contains(entry.BlamedPackageId));
        }
    }

    public static bool ToggleModMute(string? packageId)
    {
        if (string.IsNullOrWhiteSpace(packageId))
        {
            return false;
        }

        var normalized = packageId!.Trim();
        lock (Sync)
        {
            bool nowMuted;
            if (MutedModIds.Contains(normalized))
            {
                MutedModIds.Remove(normalized);
                nowMuted = false;
            }
            else
            {
                MutedModIds.Add(normalized);
                nowMuted = true;
            }

            _version++;
            return nowMuted;
        }
    }

    public static bool ToggleErrorMute(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        lock (Sync)
        {
            bool nowMuted;
            if (MutedErrorKeys.Contains(key!))
            {
                MutedErrorKeys.Remove(key!);
                nowMuted = false;
            }
            else
            {
                MutedErrorKeys.Add(key!);
                nowMuted = true;
            }

            _version++;
            return nowMuted;
        }
    }

    public static void ClearAll()
    {
        lock (Sync)
        {
            if (MutedModIds.Count == 0 && MutedErrorKeys.Count == 0)
            {
                return;
            }

            MutedModIds.Clear();
            MutedErrorKeys.Clear();
            _version++;
        }
    }

    public static void LoadFrom(IEnumerable<string>? modIds, IEnumerable<string>? errorKeys)
    {
        lock (Sync)
        {
            MutedModIds.Clear();
            MutedErrorKeys.Clear();

            if (modIds != null)
            {
                foreach (var id in modIds)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        MutedModIds.Add(id.Trim());
                    }
                }
            }

            if (errorKeys != null)
            {
                foreach (var key in errorKeys)
                {
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        MutedErrorKeys.Add(key);
                    }
                }
            }

            _version++;
        }
    }

    public static List<string> ExportModIds()
    {
        lock (Sync)
        {
            return MutedModIds.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public static List<string> ExportErrorKeys()
    {
        lock (Sync)
        {
            return MutedErrorKeys.OrderBy(x => x, StringComparer.Ordinal).ToList();
        }
    }
}
