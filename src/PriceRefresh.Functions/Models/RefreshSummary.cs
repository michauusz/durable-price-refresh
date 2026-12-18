namespace PriceRefresh.Functions.Models;

/// <summary>Final result of one price refresh run. Returned by the orchestrator and saved by SaveSummary.</summary>
public sealed record RefreshSummary(
    string InstanceId,
    IReadOnlyList<string> Categories,
    DateTime StartedAtUtc,
    DateTime CompletedAtUtc,
    int TotalProducts,
    int Updated,
    int Unchanged,
    int Failed,
    int Batches,
    int FailedBatches)
{
    public static RefreshSummary Create(
        string instanceId,
        IReadOnlyList<string> categories,
        DateTime startedAtUtc,
        DateTime completedAtUtc,
        IReadOnlyCollection<BatchResult> results) =>
        new(
            instanceId,
            categories,
            startedAtUtc,
            completedAtUtc,
            TotalProducts: results.Sum(r => r.ProductCount),
            Updated: results.Sum(r => r.Updated),
            Unchanged: results.Sum(r => r.Unchanged),
            Failed: results.Where(r => r.Failed).Sum(r => r.ProductCount),
            Batches: results.Count,
            FailedBatches: results.Count(r => r.Failed));
}
