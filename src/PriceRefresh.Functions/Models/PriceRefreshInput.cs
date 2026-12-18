namespace PriceRefresh.Functions.Models;

/// <summary>Orchestration input: the categories to refresh, already validated and normalized.</summary>
public sealed record PriceRefreshInput(IReadOnlyList<string> Categories);
