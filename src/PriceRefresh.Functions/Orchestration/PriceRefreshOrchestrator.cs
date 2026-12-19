using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;
using Microsoft.Extensions.Logging;
using PriceRefresh.Functions.Models;
using PriceRefresh.Functions.Orchestration.Activities;

namespace PriceRefresh.Functions.Orchestration;

public static class PriceRefreshOrchestrator
{
    /// <summary>
    /// Gets the products, refreshes their prices in batches (fan-out/fan-in with a limit on
    /// parallel batches), reports progress in the custom status and saves a summary.
    /// </summary>
    /// <remarks>
    /// This code must be deterministic. Durable Functions replays the orchestrator from its history
    /// after every awaited task, and each replay must make the same decisions in the same order.
    /// So: no DateTime.UtcNow (use context.CurrentUtcDateTime), no Guid.NewGuid (use context.NewGuid),
    /// no Random, no configuration reads, and no I/O. Anything like that happens in activities,
    /// whose results are stored in the history and returned unchanged on replay.
    /// </remarks>
    [Function(nameof(PriceRefreshOrchestrator))]
    public static async Task<RefreshSummary> RunAsync([OrchestrationTrigger] TaskOrchestrationContext context)
    {
        var logger = context.CreateReplaySafeLogger(nameof(PriceRefreshOrchestrator));
        var input = context.GetInput<PriceRefreshInput>()
            ?? throw new InvalidOperationException("Orchestration input is missing.");
        var startedAt = context.CurrentUtcDateTime;

        var products = await context.CallActivityAsync<IReadOnlyList<Product>>(
            GetProductsActivity.Name, input.Categories);
        var batches = BatchPlanner.CreateBatches(products, input.BatchSize);

        var progress = RefreshProgress.Start(products.Count);
        context.SetCustomStatus(progress);

        var results = new List<BatchResult>(batches.Count);
        var inFlight = new List<Task<BatchResult>>();

        // Fan-out with a limit: never more than MaxParallelBatches supplier calls at once.
        foreach (var batch in batches)
        {
            if (inFlight.Count >= input.MaxParallelBatches)
            {
                await CompleteOneAsync();
            }

            inFlight.Add(RefreshBatchAsync(context, batch, logger));
        }

        // Fan-in: wait for the batches that are still running.
        while (inFlight.Count > 0)
        {
            await CompleteOneAsync();
        }

        var summary = RefreshSummary.Create(
            context.InstanceId, input.Categories, startedAt, context.CurrentUtcDateTime, results);

        await context.CallActivityAsync(SaveSummaryActivity.Name, summary);

        logger.LogInformation(
            "Price refresh finished: {Updated} updated, {Unchanged} unchanged, {Failed} failed",
            summary.Updated, summary.Unchanged, summary.Failed);

        return summary;

        async Task CompleteOneAsync()
        {
            var finished = await Task.WhenAny(inFlight);
            inFlight.Remove(finished);

            var result = await finished;
            results.Add(result);

            progress = progress.Add(result);
            context.SetCustomStatus(progress);
        }
    }

    /// <summary>
    /// Runs one batch with the supplier retry policy. If all attempts fail, the batch is
    /// recorded as failed so the rest of the refresh can go on.
    /// </summary>
    private static async Task<BatchResult> RefreshBatchAsync(
        TaskOrchestrationContext context, PriceBatch batch, ILogger logger)
    {
        try
        {
            return await context.CallActivityAsync<BatchResult>(
                RefreshPriceBatchActivity.Name, batch, SupplierRetry.Options);
        }
        catch (TaskFailedException ex)
        {
            logger.LogWarning(
                "Batch {BatchNumber} failed ({ErrorType}): {Error}",
                batch.BatchNumber, ex.FailureDetails.ErrorType, ex.FailureDetails.ErrorMessage);

            return BatchResult.FailedBatch(batch.BatchNumber, batch.Products.Count, ex.FailureDetails.ErrorMessage);
        }
    }
}
