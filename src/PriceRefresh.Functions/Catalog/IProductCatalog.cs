using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Catalog;

public interface IProductCatalog
{
    IReadOnlyList<string> Categories { get; }

    IReadOnlyList<Product> GetProducts(IReadOnlyCollection<string> categories);
}
