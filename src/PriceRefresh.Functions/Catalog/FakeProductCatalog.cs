using Bogus;
using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Catalog;

/// <summary>
/// In-memory catalog generated with Bogus. A fixed seed makes it the same on every start,
/// so SKUs and prices are stable between runs and in tests.
/// </summary>
public sealed class FakeProductCatalog : IProductCatalog
{
    private const int Seed = 20261217;

    private static readonly string[] AllCategories = ["books", "electronics", "garden", "kitchen", "sports", "toys"];

    private readonly IReadOnlyList<Product> _products;

    public FakeProductCatalog(int productCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(productCount);

        _products = new Faker<Product>()
            .UseSeed(Seed)
            .CustomInstantiator(f => new Product(
                Sku: $"SKU-{f.IndexFaker + 1:D5}",
                Name: f.Commerce.ProductName(),
                Category: f.PickRandom(AllCategories),
                Price: Math.Round(f.Random.Decimal(5m, 500m), 2)))
            .Generate(productCount);
    }

    public IReadOnlyList<string> Categories => AllCategories;

    public IReadOnlyList<Product> GetProducts(IReadOnlyCollection<string> categories) =>
        _products.Where(p => categories.Contains(p.Category, StringComparer.OrdinalIgnoreCase)).ToList();
}
