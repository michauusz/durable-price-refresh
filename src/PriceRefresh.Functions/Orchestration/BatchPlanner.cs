using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Orchestration;

/// <summary>Splits products into numbered batches. Pure logic, so it is safe to call from the orchestrator.</summary>
public static class BatchPlanner
{
    public static IReadOnlyList<PriceBatch> CreateBatches(IReadOnlyList<Product> products, int batchSize)
    {
        ArgumentNullException.ThrowIfNull(products);
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);

        return products
            .Chunk(batchSize)
            .Select((chunk, index) => new PriceBatch(BatchNumber: index + 1, Products: chunk))
            .ToList();
    }
}
