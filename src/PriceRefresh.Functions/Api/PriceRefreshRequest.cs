using System.Text.Json.Serialization;

namespace PriceRefresh.Functions.Api;

/// <summary>
/// Body of POST /api/price-refresh. Categories may be a list or one name; omitted, empty or "all" means
/// the whole catalog. RequestId is an optional idempotency key: sending the
/// same RequestId again returns the existing refresh instead of starting a new one.
/// </summary>
public sealed record PriceRefreshRequest(
    [property: JsonConverter(typeof(CategoriesConverter))] IReadOnlyList<string>? Categories,
    string? RequestId = null);
