using PriceRefresh.Functions.Catalog;

namespace PriceRefresh.Functions.Tests.Catalog;

public class FakeProductCatalogTests
{
    [Fact]
    public void Generates_the_same_catalog_every_time()
    {
        var firstCatalog = new FakeProductCatalog(50);
        var first = firstCatalog.GetProducts(firstCatalog.Categories.ToList());
        var second = new FakeProductCatalog(50).GetProducts(firstCatalog.Categories.ToList());

        first.Should().HaveCount(50).And.Equal(second);
    }

    [Fact]
    public void Returns_only_products_of_the_requested_categories_ignoring_case()
    {
        var catalog = new FakeProductCatalog(300);

        var products = catalog.GetProducts(["Books", "toys"]);

        products.Should().NotBeEmpty()
            .And.OnlyContain(p => p.Category == "books" || p.Category == "toys");
    }

    [Fact]
    public void Gives_unique_skus_and_positive_prices()
    {
        var catalog = new FakeProductCatalog(300);

        var products = catalog.GetProducts(catalog.Categories.ToList());

        products.Select(p => p.Sku).Should().OnlyHaveUniqueItems();
        products.Should().OnlyContain(p => p.Price > 0);
    }
}
