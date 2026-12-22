using System.Text.Json;
using Microsoft.DurableTask.Client;
using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Api;

/// <summary>What GET /api/price-refresh/{id} returns.</summary>
public sealed record PriceRefreshStatus(
    string Id,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastUpdatedAt,
    RefreshProgress? Progress,
    RefreshSummary? Result,
    string? Error,
    string? CancelReason,
    PriceRefreshLinks Links)
{
    public const string Pending = "Pending";
    public const string Running = "Running";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Canceled = "Canceled";
    public const string Suspended = "Suspended";

    /// <summary>
    /// Maps Durable's instance metadata to the public status. The serialized values are read with
    /// case-insensitive JSON, so the result does not depend on Durable's own serializer settings.
    /// </summary>
    public static PriceRefreshStatus From(OrchestrationMetadata metadata, string statusUrl, string cancelUrl)
    {
        var status = ToStatus(metadata.RuntimeStatus);

        return new PriceRefreshStatus(
            Id: metadata.InstanceId,
            Status: status,
            CreatedAt: metadata.CreatedAt,
            LastUpdatedAt: metadata.LastUpdatedAt,
            Progress: Read<RefreshProgress>(metadata.SerializedCustomStatus),
            Result: status == Completed ? Read<RefreshSummary>(metadata.SerializedOutput) : null,
            Error: status == Failed ? ReadError(metadata) : null,
            CancelReason: status == Canceled ? ReadText(metadata.SerializedOutput) : null,
            Links: new PriceRefreshLinks(Self: statusUrl, Cancel: metadata.IsCompleted ? null : cancelUrl));
    }

    public static string ToStatus(OrchestrationRuntimeStatus runtimeStatus) => runtimeStatus switch
    {
        OrchestrationRuntimeStatus.Pending => Pending,
        OrchestrationRuntimeStatus.Running => Running,
        OrchestrationRuntimeStatus.Completed => Completed,
        OrchestrationRuntimeStatus.Failed => Failed,
        OrchestrationRuntimeStatus.Terminated => Canceled,
        OrchestrationRuntimeStatus.Suspended => Suspended,
        _ => runtimeStatus.ToString(),
    };

    // The stored values are not always ours: an instance can be terminated outside this API
    // (built-in Durable endpoints, func CLI, portal) with a plain-text reason. A value that does not
    // fit is left out instead of turning the whole status request into a 500.
    private static T? Read<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    // The Azure Storage backend leaves FailureDetails empty and stores the exception text as the output.
    private static string ReadError(OrchestrationMetadata metadata) =>
        metadata.FailureDetails?.ErrorMessage
        ?? FirstParagraph(ReadText(metadata.SerializedOutput))
        ?? "The refresh failed.";

    // Keeps the reason and leaves out what follows it: response headers, bodies and stack traces.
    private static string? FirstParagraph(string? text)
    {
        var lines = (text ?? string.Empty)
            .Split('\n', StringSplitOptions.TrimEntries)
            .TakeWhile(line => line.Length > 0 && !line.StartsWith("at ", StringComparison.Ordinal));
        var paragraph = string.Join(' ', lines);

        return paragraph.Length > 0 ? paragraph : null;
    }

    // A reason serialized by our client is a JSON string; one from elsewhere may be plain text.
    private static string? ReadText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : Read<string>(value) ?? value;
}

/// <summary>Where to poll and, while the refresh is not finished, how to cancel it.</summary>
public sealed record PriceRefreshLinks(string Self, string? Cancel);
