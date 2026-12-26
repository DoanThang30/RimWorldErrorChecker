using System;

namespace RimErrorChecker.Core;

internal static class StringCompat
{
    public static bool ContainsIgnoreCase(this string? source, string value)
    {
        return source != null && source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static bool ContainsOrdinal(this string? source, string value)
    {
        return source != null && source.IndexOf(value, StringComparison.Ordinal) >= 0;
    }
}
