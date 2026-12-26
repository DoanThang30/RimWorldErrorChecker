using System;
using System.Collections.Generic;
using System.IO;

namespace RimErrorChecker.Core;

internal static class SafePathHelper
{
    public static bool TryBuildAllowedFolderUri(
        string? dir,
        IEnumerable<string?>? allowedRoots,
        out string fileUri)
    {
        fileUri = string.Empty;

        if (string.IsNullOrWhiteSpace(dir) || allowedRoots == null)
        {
            return false;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(dir!);
        }
        catch
        {
            return false;
        }

        if (!Directory.Exists(fullPath))
        {
            return false;
        }

        var normalizedTarget = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var matched = false;

        foreach (var root in allowedRoots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            try
            {
                var normalizedRoot = Path.GetFullPath(root!)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(normalizedTarget, normalizedRoot, StringComparison.OrdinalIgnoreCase))
                {
                    matched = true;
                    break;
                }
            }
            catch
            {
                // Skip unreadable/invalid mod root entries.
            }
        }

        if (!matched)
        {
            return false;
        }

        var withTrailingSlash = fullPath[fullPath.Length - 1] == Path.DirectorySeparatorChar
            ? fullPath
            : fullPath + Path.DirectorySeparatorChar;

        if (!Uri.TryCreate(withTrailingSlash, UriKind.Absolute, out var uri) || !uri.IsFile)
        {
            return false;
        }

        fileUri = uri.AbsoluteUri;
        return true;
    }
}
