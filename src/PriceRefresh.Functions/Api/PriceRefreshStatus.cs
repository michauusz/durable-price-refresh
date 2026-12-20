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
            Error: status == Failed ? metadata.FailureDetails?.ErrorMessage ?? "The refresh failed." : null,
            CancelReason: status == Canceled ? Read<string>(metadata.SerializedOutput) : null,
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

    private static T? Read<T>(string? json) =>
        string.IsNullOrWhiteSpace(json) ? default : JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web);
}

/// <summary>Where to poll and, while the refresh is not finished, how to cancel it.</summary>
public sealed record PriceRefreshLinks(string Self, string? Cancel);
