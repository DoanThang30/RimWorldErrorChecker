using System;
using System.IO;
using System.Text;
using Verse;

namespace RimErrorChecker.Core;

public static class ReportExporter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static bool TrySaveReport(string markdownContent, out string savedPath, out string error)
    {
        savedPath = string.Empty;
        error = string.Empty;

        try
        {
            var reportsDir = Path.Combine(GenFilePaths.SaveDataFolderPath, "RimErrorChecker_Reports");
            Directory.CreateDirectory(reportsDir);

            var fileName = BuildUniqueReportFileName(
                DateTime.UtcNow,
                candidate => File.Exists(Path.Combine(reportsDir, candidate)));

            if (Path.GetFileName(fileName) != fileName || fileName.ContainsOrdinal(".."))
            {
                throw new InvalidOperationException("Generated report filename was invalid.");
            }

            var fullPath = Path.Combine(reportsDir, fileName);
            File.WriteAllText(fullPath, markdownContent ?? string.Empty, Utf8NoBom);
            savedPath = fullPath;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    internal static string BuildUniqueReportFileName(DateTime nowUtc, Func<string, bool> exists)
    {
        var stamp = nowUtc.ToString("yyyyMMdd_HHmmss");
        var baseName = $"RimErrorChecker_{stamp}.md";
        if (!exists(baseName))
        {
            return baseName;
        }

        var suffix = 2;
        string candidate;
        do
        {
            candidate = $"RimErrorChecker_{stamp}_{suffix}.md";
            suffix++;
        }
        while (exists(candidate));

        return candidate;
    }
}
