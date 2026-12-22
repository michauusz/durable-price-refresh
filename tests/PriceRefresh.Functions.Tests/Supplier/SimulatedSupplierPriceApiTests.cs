using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PriceRefresh.Functions.Supplier;

namespace PriceRefresh.Functions.Tests.Supplier;

public class SimulatedSupplierPriceApiTests
{
    [Fact]
    public async Task Returns_a_price_for_every_product_within_ten_percent()
    {
        var products = TestData.Products(50);
        var api = CreateApi(failureRate: 0, seed: 1);

        var prices = await api.GetPricesAsync(products, TestContext.Current.CancellationToken);

        prices.Select(p => p.Sku).Should().Equal(products.Select(p => p.Sku));
        foreach (var (product, price) in products.Zip(prices))
        {
            price.Price.Should().BeInRange(Math.Round(product.Price * 0.9m, 2), Math.Round(product.Price * 1.1m, 2));
        }
    }

    [Fact]
    public async Task Changes_some_prices_and_keeps_others()
    {
        var products = TestData.Products(50);

        var prices = await CreateApi(failureRate: 0, seed: 1).GetPricesAsync(products, TestContext.Current.CancellationToken);

        var changed = products.Zip(prices).Count(pair => pair.First.Price != pair.Second.Price);
        changed.Should().BeInRange(1, 49);
    }

    [Fact]
    public async Task Gives_the_same_prices_for_the_same_seed()
    {
        var products = TestData.Products(20);

        var first = await CreateApi(failureRate: 0, seed: 7).GetPricesAsync(products, TestContext.Current.CancellationToken);
        var second = await CreateApi(failureRate: 0, seed: 7).GetPricesAsync(products, TestContext.Current.CancellationToken);

        first.Should().Equal(second);
    }

    [Fact]
    public async Task Fails_with_429_or_503_when_the_supplier_is_down()
    {
        var api = CreateApi(failureRate: 1, seed: 3);

        var act = () => api.GetPricesAsync(TestData.Products(5), TestContext.Current.CancellationToken);

        var error = await act.Should().ThrowAsync<SupplierApiException>();
        error.Which.StatusCode.Should().BeOneOf(HttpStatusCode.TooManyRequests, HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task One_seeded_instance_keeps_drawing_new_numbers_across_calls()
    {
        // The app uses one instance for all calls; a fresh sequence per call would make every call
        // fail or every call succeed.
        var api = CreateApi(failureRate: 0.5, seed: 11);
        int failures = 0, successes = 0;

        for (var i = 0; i < 40; i++)
        {
            try
            {
                await api.GetPricesAsync(TestData.Products(1), TestContext.Current.CancellationToken);
                successes++;
            }
            catch (SupplierApiException)
            {
                failures++;
            }
        }

        failures.Should().BePositive();
        successes.Should().BePositive();
    }

    [Fact]
    public async Task Can_be_called_from_many_activities_at_once()
    {
        var api = CreateApi(failureRate: 0, seed: 5);

        var calls = Enumerable.Range(0, 50)
            .Select(_ => api.GetPricesAsync(TestData.Products(20), TestContext.Current.CancellationToken));
        var results = await Task.WhenAll(calls);

        // An unsynchronized Random under contention can start returning zeros; every price must stay valid.
        results.Should().OnlyContain(prices => prices.Count == 20 && prices.All(p => p.Price > 0));
    }

    private static SimulatedSupplierPriceApi CreateApi(double failureRate, int seed) =>
        new(
            Options.Create(new SupplierApiOptions
            {
                MinDelayMilliseconds = 0,
                MaxDelayMilliseconds = 0,
                FailureRate = failureRate,
                Seed = seed,
            }),
            NullLogger<SimulatedSupplierPriceApi>.Instance);
}
