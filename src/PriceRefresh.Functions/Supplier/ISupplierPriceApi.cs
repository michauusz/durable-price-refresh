using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Supplier;

/// <summary>The supplier's price API. It is slow, rate limited and sometimes fails.</summary>
public interface ISupplierPriceApi
{
    /// <summary>Returns the current supplier price for every product in the request.</summary>
    /// <exception cref="SupplierApiException">The supplier answered with 429 or 503.</exception>
    Task<IReadOnlyList<SupplierPrice>> GetPricesAsync(IReadOnlyList<Product> products, CancellationToken cancellationToken);
}

public sealed record SupplierPrice(string Sku, decimal Price);
