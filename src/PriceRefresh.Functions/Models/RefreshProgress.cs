namespace PriceRefresh.Functions.Models;

/// <summary>
/// Progress shown in the orchestration's custom status. Counts products:
/// Processed includes products of failed batches, Failed counts only those.
/// </summary>
public sealed record RefreshProgress(int Total, int Processed, int Failed)
{
    public static RefreshProgress Start(int total) => new(total, Processed: 0, Failed: 0);

    public RefreshProgress Add(BatchResult result) =>
        this with
        {
            Processed = Processed + result.ProductCount,
            Failed = Failed + (result.Failed ? result.ProductCount : 0),
        };
}
