using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Storage;

/// <summary>Stores refreshed prices. Writes must be idempotent: an activity can run more than once.</summary>
public interface IPriceStore
{
    Task SavePricesAsync(IReadOnlyList<Product> refreshedProducts, CancellationToken cancellationToken);
}
