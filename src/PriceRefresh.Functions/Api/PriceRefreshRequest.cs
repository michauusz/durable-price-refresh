namespace PriceRefresh.Functions.Api;

/// <summary>
/// Body of POST /api/price-refresh. Categories may be omitted, empty or contain "all"
/// to refresh the whole catalog. RequestId is an optional idempotency key: sending the
/// same RequestId again returns the existing refresh instead of starting a new one.
/// </summary>
public sealed record PriceRefreshRequest(IReadOnlyList<string>? Categories, string? RequestId = null);
