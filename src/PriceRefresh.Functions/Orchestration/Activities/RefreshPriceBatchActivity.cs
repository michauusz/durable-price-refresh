using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using PriceRefresh.Functions.Models;
using PriceRefresh.Functions.Storage;
using PriceRefresh.Functions.Supplier;

namespace PriceRefresh.Functions.Orchestration.Activities;

public sealed class RefreshPriceBatchActivity(
    ISupplierPriceApi supplierApi,
    IPriceStore priceStore,
    ILogger<RefreshPriceBatchActivity> logger)
{
    public const string Name = "RefreshPriceBatch";

    /// <summary>
    /// Gets new prices for one batch from the supplier and saves them.
    /// A supplier error is not caught here: the activity fails and the orchestrator decides what to do.
    /// </summary>
    [Function(Name)]
    public async Task<BatchResult> RunAsync([ActivityTrigger] PriceBatch batch, FunctionContext context)
    {
        var cancellationToken = context.CancellationToken;

        var supplierPrices = await supplierApi.GetPricesAsync(batch.Products, cancellationToken);
        // Built by hand rather than with ToDictionary: a supplier that repeats a SKU should not
        // fail the batch. The last price for a SKU wins.
        var newPriceBySku = new Dictionary<string, decimal>();
        foreach (var price in supplierPrices)
        {
            newPriceBySku[price.Sku] = price.Price;
        }

        var refreshed = batch.Products
            .Select(p => newPriceBySku.TryGetValue(p.Sku, out var price) ? p with { Price = price } : p)
            .ToList();

        await priceStore.SavePricesAsync(refreshed, cancellationToken);

        var updated = batch.Products.Zip(refreshed).Count(pair => pair.First.Price != pair.Second.Price);

        logger.LogInformation(
            "Batch {BatchNumber}: {Updated} of {Count} prices changed", batch.BatchNumber, updated, batch.Products.Count);

        return BatchResult.Succeeded(batch.BatchNumber, batch.Products.Count, updated);
    }
}
