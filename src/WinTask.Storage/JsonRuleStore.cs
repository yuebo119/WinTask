using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Storage;

/// <summary>Persists process rules to rules.json with source-generated JSON and atomic replace.</summary>
public sealed class JsonRuleStore : IRuleStore
{
    public const long MaxRulesBytes = 512 * 1024;
    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonRuleStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(StoragePaths.RootDirectory, "rules.json");
    }

    public string FilePath => _filePath;

    public async ValueTask<Result<IReadOnlyList<ProcessRule>>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_filePath))
            {
                return Result<IReadOnlyList<ProcessRule>>.Success(Array.Empty<ProcessRule>());
            }

            var info = new FileInfo(_filePath);
            if (info.Length > MaxRulesBytes)
            {
                return Result<IReadOnlyList<ProcessRule>>.Failure(WinTaskErrorCodes.SettingsCorrupt, "规则文件超过大小限制", "rules-load");
            }

            string json = await File.ReadAllTextAsync(_filePath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
            {
                return Result<IReadOnlyList<ProcessRule>>.Success(Array.Empty<ProcessRule>());
            }

            List<ProcessRule>? rules = JsonSerializer.Deserialize(json, DomainJsonContext.Default.ListProcessRule);
            if (rules is null)
            {
                return Result<IReadOnlyList<ProcessRule>>.Success(Array.Empty<ProcessRule>());
            }

            if (rules.Count > ProcessRuleNormalization.MaxRules)
            {
                return Result<IReadOnlyList<ProcessRule>>.Failure(WinTaskErrorCodes.SettingsCorrupt, "规则数量超过限制", "rules-load");
            }

            var normalized = new List<ProcessRule>(rules.Count);
            for (int i = 0; i < rules.Count; i++)
            {
                ProcessRule? rule = ProcessRuleNormalization.Normalize(rules[i]);
                if (rule is not null)
                {
                    normalized.Add(rule);
                }
            }

            return Result<IReadOnlyList<ProcessRule>>.Success(normalized);
        }
        catch (JsonException)
        {
            return Result<IReadOnlyList<ProcessRule>>.Failure(WinTaskErrorCodes.SettingsCorrupt, "规则文件损坏", "rules-load");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<IReadOnlyList<ProcessRule>>.Failure(WinTaskErrorCodes.PermissionDenied, "无法读取规则文件", "rules-load");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask<Result<bool>> SaveAsync(IReadOnlyList<ProcessRule> rules, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rules);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string tempPath = _filePath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            string? directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (rules.Count > ProcessRuleNormalization.MaxRules)
            {
                return Result<bool>.Failure(WinTaskErrorCodes.InvalidArgument, "规则数量超过限制", "rules-save");
            }

            var normalized = new List<ProcessRule>(rules.Count);
            for (int i = 0; i < rules.Count; i++)
            {
                ProcessRule? rule = ProcessRuleNormalization.Normalize(rules[i]);
                if (rule is null)
                {
                    return Result<bool>.Failure(WinTaskErrorCodes.InvalidArgument, "规则内容无效", "rules-save");
                }

                normalized.Add(rule);
            }

            string json = JsonSerializer.Serialize(normalized, DomainJsonContext.Default.ListProcessRule);
            var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            if (encoding.GetByteCount(json) > MaxRulesBytes)
            {
                return Result<bool>.Failure(WinTaskErrorCodes.InvalidArgument, "规则文件超过大小限制", "rules-save");
            }

            await File.WriteAllTextAsync(tempPath, json, encoding, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, _filePath, overwrite: true);
            return Result<bool>.Success(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (Exception cleanupEx) when (cleanupEx is IOException or UnauthorizedAccessException)
            {
                // Best-effort temp cleanup.
            }

            return Result<bool>.Failure(
                ex is UnauthorizedAccessException ? WinTaskErrorCodes.PermissionDenied : WinTaskErrorCodes.SourceFailed,
                "无法写入规则文件",
                "rules-save");
        }
        finally
        {
            _gate.Release();
        }
    }
}
