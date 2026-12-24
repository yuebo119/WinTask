using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace WinTask.Domain;

/// <summary>Source-generated JSON metadata shared by rule import/export, CLI output and MCP.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ProcessRule))]
[JsonSerializable(typeof(List<ProcessRule>))]
[JsonSerializable(typeof(List<CliProcessInfo>))]
[JsonSerializable(typeof(CliPerformanceInfo))]
[JsonSerializable(typeof(List<CliServiceInfo>))]
[JsonSerializable(typeof(List<CliStartupInfo>))]
[JsonSerializable(typeof(CliHistoryResult))]
[JsonSerializable(typeof(CliDiagnosisResult))]
[JsonSerializable(typeof(CliExportResult))]
[JsonSerializable(typeof(CliErrorInfo))]
[JsonSerializable(typeof(List<McpProcessInfo>))]
[JsonSerializable(typeof(McpPerformanceInfo))]
[JsonSerializable(typeof(List<McpHistoryFrameInfo>))]
[JsonSerializable(typeof(List<McpDiagnosisInfo>))]
[JsonSerializable(typeof(List<McpServiceInfo>))]
[JsonSerializable(typeof(List<McpStartupInfo>))]
public partial class DomainJsonContext : JsonSerializerContext
{
}
