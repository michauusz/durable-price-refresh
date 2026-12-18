using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;
using Microsoft.Extensions.Logging;
using PriceRefresh.Functions.Models;
using PriceRefresh.Functions.Orchestration.Activities;

namespace PriceRefresh.Functions.Orchestration;

public static class PriceRefreshOrchestrator
{
    private const int BatchSize = 20;

    /// <summary>
    /// Gets the products, refreshes their prices batch by batch and saves a summary.
    /// Batches run one after another for now; parallel batches with retries come next.
    /// </summary>
    [Function(nameof(PriceRefreshOrchestrator))]
    public static async Task<RefreshSummary> RunAsync([OrchestrationTrigger] TaskOrchestrationContext context)
    {
        // The orchestrator is replayed from its history many times, so it must be deterministic:
        // use context.CurrentUtcDateTime instead of DateTime.UtcNow, and do all I/O in activities.
        var logger = context.CreateReplaySafeLogger(nameof(PriceRefreshOrchestrator));
        var input = context.GetInput<PriceRefreshInput>()
            ?? throw new InvalidOperationException("Orchestration input is missing.");
        var startedAt = context.CurrentUtcDateTime;

        var products = await context.CallActivityAsync<IReadOnlyList<Product>>(
            GetProductsActivity.Name, input.Categories);

        var results = new List<BatchResult>();
        var batchNumber = 0;

        foreach (var chunk in products.Chunk(BatchSize))
        {
            batchNumber++;
            try
            {
                results.Add(await context.CallActivityAsync<BatchResult>(
                    RefreshPriceBatchActivity.Name, new PriceBatch(batchNumber, chunk)));
            }
            catch (TaskFailedException ex)
            {
                // One failed batch should not stop the whole refresh.
                logger.LogWarning("Batch {BatchNumber} failed: {Error}", batchNumber, ex.FailureDetails.ErrorMessage);
                results.Add(BatchResult.FailedBatch(batchNumber, chunk.Length, ex.FailureDetails.ErrorMessage));
            }
        }

        var summary = RefreshSummary.Create(
            context.InstanceId, input.Categories, startedAt, context.CurrentUtcDateTime, results);

        await context.CallActivityAsync(SaveSummaryActivity.Name, summary);

        return summary;
    }
}
