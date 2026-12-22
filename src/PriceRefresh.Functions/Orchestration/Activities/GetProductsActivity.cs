using Microsoft.Azure.Functions.Worker;
using PriceRefresh.Functions.Catalog;
using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Orchestration.Activities;

public sealed class GetProductsActivity(IProductCatalog catalog)
{
    public const string Name = "GetProducts";

    /// <summary>
    /// Returns the products of the given categories. Simplification: current prices come from the
    /// fixed sample catalog, so every run compares supplier prices with the same starting prices.
    /// In a real shop this activity would read the catalog database the refresh writes to.
    /// </summary>
    [Function(Name)]
    public IReadOnlyList<Product> Run([ActivityTrigger] IReadOnlyList<string> categories) =>
        catalog.GetProducts(categories.ToList());
}
