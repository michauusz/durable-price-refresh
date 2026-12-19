namespace PriceRefresh.Functions.Orchestration;

/// <summary>
/// How the refresh is split. Bound from the "PriceRefresh" configuration section by the HTTP starter
/// and passed to the orchestrator in its input (the orchestrator must not read configuration itself).
/// </summary>
public sealed class PriceRefreshOptions
{
    public const string SectionName = "PriceRefresh";

    /// <summary>Products per supplier call.</summary>
    public int BatchSize { get; set; } = 20;

    /// <summary>Batches processed at the same time, to stay within the supplier's rate limit.</summary>
    public int MaxParallelBatches { get; set; } = 4;
}
