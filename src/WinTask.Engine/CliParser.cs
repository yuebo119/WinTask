using System;
using System.Collections.Generic;
using System.Globalization;
using WinTask.Domain;

namespace WinTask.Engine;

public enum CliCommand
{
    Help = 0,
    Version = 1,
    Processes = 2,
    Performance = 3,
    Services = 4,
    Startup = 5,
    History = 6,
    Diagnosis = 7,
    Export = 8,
}

public sealed record CliOptions(
    CliCommand Command,
    bool Json = false,
    string Range = "24h",
    long? FromUnixMs = null,
    long? ToUnixMs = null,
    string? ExportSource = null,
    string? Format = null,
    string? OutputPath = null,
    bool Overwrite = false,
    bool Redact = true,
    string? DatabasePath = null,
    int Limit = 50,
    LanguagePreference Language = LanguagePreference.System);

/// <summary>Strict argument parser for the single-exe read-only CLI (`WinTask.exe --cli ...`).</summary>
public static class CliParser
{
    public const string SchemaVersion = "1";

    public static Result<CliOptions> Parse(IReadOnlyList<string> args)
    {
        CliCommand? command = null;
        bool json = false;
        string range = "24h";
        long? from = null;
        long? to = null;
        string? exportSource = null;
        string? format = null;
        string? output = null;
        bool overwrite = false;
        bool redact = true;
        string? db = null;
        int limit = 50;
        LanguagePreference language = LanguagePreference.System;
        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (string.Equals(arg, "--json", StringComparison.OrdinalIgnoreCase))
            {
                json = true;
            }
            else if (string.Equals(arg, "--overwrite", StringComparison.OrdinalIgnoreCase))
            {
                overwrite = true;
            }
            else if (string.Equals(arg, "--no-redact", StringComparison.OrdinalIgnoreCase))
            {
                redact = false;
            }
            else if (string.Equals(arg, "--redact", StringComparison.OrdinalIgnoreCase))
            {
                redact = true;
            }
            else if (TryReadValue(args, ref i, arg, "--lang", out string? langValue))
            {
                bool valid = true;
                language = (langValue ?? string.Empty).Trim().ToLowerInvariant() switch
                {
                    "zh" or "zh-cn" or "zh-hans" => LanguagePreference.SimplifiedChinese,
                    "en" or "en-us" => LanguagePreference.English,
                    "system" or "auto" => LanguagePreference.System,
                    _ => SetInvalidLanguage(out valid),
                };
                if (!valid)
                {
                    return Result<CliOptions>.Failure(WinTaskErrorCodes.InvalidArgument, "--lang 只支持 zh / en / system", "cli-parse");
                }
            }
            else if (string.Equals(arg, "--help", StringComparison.OrdinalIgnoreCase) || string.Equals(arg, "-h", StringComparison.OrdinalIgnoreCase))
            {
                return Result<CliOptions>.Success(new CliOptions(CliCommand.Help, Language: language));
            }
            else if (string.Equals(arg, "--version", StringComparison.OrdinalIgnoreCase))
            {
                return Result<CliOptions>.Success(new CliOptions(CliCommand.Version, Json: json, Language: language));
            }
            else if (TryReadValue(args, ref i, arg, "--range", out string? rangeValue))
            {
                if (rangeValue is not ("1h" or "24h" or "7d"))
                {
                    return Result<CliOptions>.Failure(WinTaskErrorCodes.InvalidArgument, "--range 只支持 1h / 24h / 7d", "cli-parse");
                }

                range = rangeValue;
            }
            else if (TryReadValue(args, ref i, arg, "--from", out string? fromValue))
            {
                if (!long.TryParse(fromValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) || parsed <= 0)
                {
                    return Result<CliOptions>.Failure(WinTaskErrorCodes.InvalidArgument, "--from 需要 Unix 毫秒时间戳", "cli-parse");
                }

                from = parsed;
            }
            else if (TryReadValue(args, ref i, arg, "--to", out string? toValue))
            {
                if (!long.TryParse(toValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) || parsed <= 0)
                {
                    return Result<CliOptions>.Failure(WinTaskErrorCodes.InvalidArgument, "--to 需要 Unix 毫秒时间戳", "cli-parse");
                }

                to = parsed;
            }
            else if (TryReadValue(args, ref i, arg, "--format", out string? formatValue))
            {
                if (formatValue is not ("csv" or "json" or "wtrace"))
                {
                    return Result<CliOptions>.Failure(WinTaskErrorCodes.InvalidArgument, "--format 只支持 csv / json / wtrace", "cli-parse");
                }

                format = formatValue;
            }
            else if (TryReadValue(args, ref i, arg, "--output", out string? outputValue))
            {
                output = outputValue;
            }
            else if (TryReadValue(args, ref i, arg, "--db", out string? dbValue))
            {
                db = dbValue;
            }
            else if (TryReadValue(args, ref i, arg, "--limit", out string? limitValue))
            {
                if (!int.TryParse(limitValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) || parsed is < 1 or > 500)
                {
                    return Result<CliOptions>.Failure(WinTaskErrorCodes.InvalidArgument, "--limit 范围为 1–500", "cli-parse");
                }

                limit = parsed;
            }
            else if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                return Result<CliOptions>.Failure(WinTaskErrorCodes.InvalidArgument, "未知参数：" + arg, "cli-parse");
            }
            else if (command is null)
            {
                command = arg.ToLowerInvariant() switch
                {
                    "processes" or "process" or "ps" => CliCommand.Processes,
                    "performance" or "perf" => CliCommand.Performance,
                    "services" or "service" => CliCommand.Services,
                    "startup" => CliCommand.Startup,
                    "history" => CliCommand.History,
                    "diagnosis" or "diag" => CliCommand.Diagnosis,
                    "export" => CliCommand.Export,
                    "help" => CliCommand.Help,
                    "version" => CliCommand.Version,
                    _ => null,
                };
                if (command is null)
                {
                    return Result<CliOptions>.Failure(WinTaskErrorCodes.InvalidArgument, "未知子命令：" + arg, "cli-parse");
                }
            }
            else if (command == CliCommand.Export && exportSource is null)
            {
                if (arg is not ("history" or "diagnosis"))
                {
                    return Result<CliOptions>.Failure(WinTaskErrorCodes.InvalidArgument, "export 仅支持 history / diagnosis", "cli-parse");
                }

                exportSource = arg;
            }
            else
            {
                return Result<CliOptions>.Failure(WinTaskErrorCodes.InvalidArgument, "多余参数：" + arg, "cli-parse");
            }
        }

        if (command is null)
        {
            return Result<CliOptions>.Success(new CliOptions(CliCommand.Help, Language: language));
        }

        if (command == CliCommand.Export)
        {
            if (exportSource is null)
            {
                return Result<CliOptions>.Failure(WinTaskErrorCodes.InvalidArgument, "export 需要来源：history 或 diagnosis", "cli-parse");
            }

            if (string.IsNullOrWhiteSpace(output))
            {
                return Result<CliOptions>.Failure(WinTaskErrorCodes.InvalidArgument, "export 需要 --output <path>", "cli-parse");
            }

            string expectedFormat = exportSource == "history" ? "csv|json|wtrace" : "csv|json";
            string effectiveFormat = format ?? "json";
            if (exportSource == "history" && effectiveFormat == "wtrace")
            {
                format = "wtrace";
            }
            else if (effectiveFormat is not ("csv" or "json"))
            {
                return Result<CliOptions>.Failure(WinTaskErrorCodes.InvalidArgument, exportSource + " 导出仅支持 " + expectedFormat, "cli-parse");
            }
            else
            {
                format = effectiveFormat;
            }
        }

        return Result<CliOptions>.Success(new CliOptions(
            command.Value,
            json,
            range,
            from,
            to,
            exportSource,
            format,
            output,
            overwrite,
            redact,
            db,
            limit,
            language));
    }

    private static LanguagePreference SetInvalidLanguage(out bool valid)
    {
        valid = false;
        return LanguagePreference.System;
    }

    private static bool TryReadValue(IReadOnlyList<string> args, ref int index, string arg, string flag, out string? value)
    {
        if (string.Equals(arg, flag, StringComparison.OrdinalIgnoreCase))
        {
            if (index + 1 >= args.Count)
            {
                value = null;
                return true;
            }

            index++;
            value = args[index];
            return true;
        }

        if (arg.StartsWith(flag + "=", StringComparison.OrdinalIgnoreCase))
        {
            value = arg[(flag.Length + 1)..];
            return true;
        }

        value = null;
        return false;
    }
}

/// <summary>Builds the stable schemaVersion=1 CLI JSON envelope around source-generated payload JSON.</summary>
public static class CliEnvelope
{
    public static string Success(string command, string dataJson, long generatedAtUnixMs = 0) =>
        "{\"schemaVersion\":" + CliParser.SchemaVersion
        + ",\"command\":\"" + Escape(command) + "\""
        + ",\"ok\":true,\"generatedAtUnixMs\":" + generatedAtUnixMs.ToString(CultureInfo.InvariantCulture)
        + ",\"data\":" + dataJson + "}";

    public static string Failure(string command, string code, string message, string? stage = null) =>
        "{\"schemaVersion\":" + CliParser.SchemaVersion
        + ",\"command\":\"" + Escape(command) + "\""
        + ",\"ok\":false,\"error\":{\"code\":\"" + Escape(code) + "\",\"message\":\"" + Escape(message) + "\""
        + (stage is null ? string.Empty : ",\"stage\":\"" + Escape(stage) + "\"")
        + "}}";

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal);
}
