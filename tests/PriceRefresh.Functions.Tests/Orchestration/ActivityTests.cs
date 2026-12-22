using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging.Abstractions;
using PriceRefresh.Functions.Catalog;
using PriceRefresh.Functions.Models;
using PriceRefresh.Functions.Orchestration.Activities;
using PriceRefresh.Functions.Storage;
using PriceRefresh.Functions.Supplier;

namespace PriceRefresh.Functions.Tests.Orchestration;

public class RefreshPriceBatchActivityTests
{
    private readonly ISupplierPriceApi _supplier = Substitute.For<ISupplierPriceApi>();
    private readonly IPriceStore _store = Substitute.For<IPriceStore>();
    private readonly FunctionContext _context = Substitute.For<FunctionContext>();
    private readonly RefreshPriceBatchActivity _activity;

    public RefreshPriceBatchActivityTests()
    {
        _activity = new RefreshPriceBatchActivity(_supplier, _store, NullLogger<RefreshPriceBatchActivity>.Instance);
    }

    [Fact]
    public async Task Saves_the_new_prices_and_counts_how_many_changed()
    {
        var products = TestData.Products(3); // prices 11, 12, 13
        _supplier.GetPricesAsync(products, Arg.Any<CancellationToken>()).Returns(
        [
            new SupplierPrice("SKU-00001", 11m),   // unchanged
            new SupplierPrice("SKU-00002", 12.5m), // changed
            new SupplierPrice("SKU-00003", 9.99m), // changed
        ]);

        var result = await _activity.RunAsync(new PriceBatch(4, products), _context);

        result.Should().Be(BatchResult.Succeeded(batchNumber: 4, productCount: 3, updated: 2));
        await _store.Received(1).SavePricesAsync(
            Arg.Is<IReadOnlyList<Product>>(saved =>
                saved.Select(p => p.Price).SequenceEqual(new[] { 11m, 12.5m, 9.99m })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Keeps_the_current_price_when_the_supplier_returns_none_for_a_product()
    {
        var products = TestData.Products(2); // prices 11, 12
        _supplier.GetPricesAsync(products, Arg.Any<CancellationToken>())
            .Returns([new SupplierPrice("SKU-00002", 15m)]);

        var result = await _activity.RunAsync(new PriceBatch(1, products), _context);

        result.Should().Be(BatchResult.Succeeded(batchNumber: 1, productCount: 2, updated: 1));
        await _store.Received(1).SavePricesAsync(
            Arg.Is<IReadOnlyList<Product>>(saved => saved.Select(p => p.Price).SequenceEqual(new[] { 11m, 15m })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uses_the_last_price_when_the_supplier_repeats_a_sku()
    {
        var products = TestData.Products(1); // price 11
        _supplier.GetPricesAsync(products, Arg.Any<CancellationToken>())
            .Returns([new SupplierPrice("SKU-00001", 12m), new SupplierPrice("SKU-00001", 13m)]);

        var result = await _activity.RunAsync(new PriceBatch(1, products), _context);

        result.Should().Be(BatchResult.Succeeded(batchNumber: 1, productCount: 1, updated: 1));
        await _store.Received(1).SavePricesAsync(
            Arg.Is<IReadOnlyList<Product>>(saved => saved.Single().Price == 13m), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Lets_a_supplier_error_fail_the_activity_and_saves_nothing()
    {
        _supplier.GetPricesAsync(Arg.Any<IReadOnlyList<Product>>(), Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<SupplierPrice>>(_ => throw new SupplierApiException(HttpStatusCode.TooManyRequests));

        var act = () => _activity.RunAsync(new PriceBatch(1, TestData.Products(2)), _context);

        // The orchestrator's retry policy decides what to do, so the activity must not hide the error.
        await act.Should().ThrowAsync<SupplierApiException>();
        await _store.DidNotReceive().SavePricesAsync(Arg.Any<IReadOnlyList<Product>>(), Arg.Any<CancellationToken>());
    }
}

public class GetProductsAndSaveSummaryActivityTests
{
    [Fact]
    public void GetProducts_returns_the_catalog_products_of_the_categories()
    {
        var catalog = Substitute.For<IProductCatalog>();
        var books = TestData.Products(2);
        catalog.GetProducts(Arg.Is<IReadOnlyCollection<string>>(c => c.SequenceEqual(new[] { "books" }))).Returns(books);

        new GetProductsActivity(catalog).Run(["books"]).Should().Equal(books);
    }

    [Fact]
    public async Task SaveSummary_passes_the_summary_to_the_store()
    {
        var store = Substitute.For<ISummaryStore>();
        var summary = new RefreshSummary("id-1", ["books"], DateTime.UtcNow, DateTime.UtcNow, 1, 1, 0, 0, 1, 0);

        await new SaveSummaryActivity(store).RunAsync(summary, Substitute.For<FunctionContext>());

        await store.Received(1).SaveSummaryAsync(summary, Arg.Any<CancellationToken>());
    }
}
