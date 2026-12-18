namespace PriceRefresh.Functions.Api;

/// <summary>
/// Body of POST /api/price-refresh. Categories may be omitted, empty or contain "all"
/// to refresh the whole catalog.
/// </summary>
public sealed record PriceRefreshRequest(IReadOnlyList<string>? Categories);
