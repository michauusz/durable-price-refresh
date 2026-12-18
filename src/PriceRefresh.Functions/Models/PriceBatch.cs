namespace PriceRefresh.Functions.Models;

/// <summary>A group of products refreshed with one call to the supplier API.</summary>
public sealed record PriceBatch(int BatchNumber, IReadOnlyList<Product> Products);
