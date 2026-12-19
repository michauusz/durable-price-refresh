namespace PriceRefresh.Functions.Models;

/// <summary>
/// Orchestration input: validated categories plus the batching settings.
/// Settings travel in the input so every replay sees the same values.
/// </summary>
public sealed record PriceRefreshInput(IReadOnlyList<string> Categories, int BatchSize, int MaxParallelBatches);
