using System;
using System.IO;
using System.Text;

namespace WinTask.UI;

public enum LegalDocumentKind
{
    License = 0,
    ThirdParty = 1,
}

/// <summary>
/// Loads the license and third-party notices embedded from the repository root so the About page
/// can display the exact texts shipped with the application without network access.
/// </summary>
public static class LegalDocuments
{
    private const string LicenseResource = "WinTask.UI.license.txt";
    private const string ThirdPartyResource = "WinTask.UI.third-party-notices.txt";
    private static string? s_license;
    private static string? s_thirdParty;

    public static string Get(LegalDocumentKind kind) => kind switch
    {
        LegalDocumentKind.License => s_license ??= Load(LicenseResource, "WinTask is licensed under the MIT License. The embedded LICENSE text is unavailable in this build."),
        LegalDocumentKind.ThirdParty => s_thirdParty ??= FormatNotice(Load(ThirdPartyResource, "Third-party notices are unavailable in this build.")),
        _ => string.Empty,
    };

    private static string FormatNotice(string markdown)
    {
        var builder = new StringBuilder(markdown.Length + 64);
        string[] lines = markdown.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd();
            if (line.StartsWith("|", StringComparison.Ordinal))
            {
                if (line.StartsWith("|---", StringComparison.Ordinal)
                    || line.StartsWith("| Component |", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string[] cells = line.Trim('|').Split('|');
                if (cells.Length == 4)
                {
                    builder.Append("  - ")
                        .Append(cells[0].Trim()).Append(" · ")
                        .Append(cells[1].Trim()).Append(" · ")
                        .Append(cells[2].Trim()).Append(" · ")
                        .AppendLine(cells[3].Trim());
                }

                continue;
            }

            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                string title = line[2..].Trim();
                builder.AppendLine(title);
                builder.AppendLine(new string('=', Math.Min(72, title.Length)));
                continue;
            }

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                string title = line[3..].Trim();
                builder.AppendLine();
                builder.AppendLine(title);
                builder.AppendLine(new string('-', Math.Min(72, title.Length)));
                continue;
            }

            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                builder.AppendLine();
                builder.AppendLine(line[4..].Trim());
                continue;
            }

            builder.AppendLine(line);
        }

        return builder.ToString().Trim();
    }

    private static string Load(string resourceName, string fallback)
    {
        try
        {
            using Stream? stream = typeof(LegalDocuments).Assembly.GetManifestResourceStream(resourceName);
            if (stream is null)
            {
                return fallback;
            }

            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string text = reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
            return string.IsNullOrEmpty(text) ? fallback : text;
        }
        catch (IOException)
        {
            return fallback;
        }
    }
}
