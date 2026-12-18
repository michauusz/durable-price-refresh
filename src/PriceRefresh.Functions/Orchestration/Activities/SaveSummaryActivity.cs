using Microsoft.Azure.Functions.Worker;
using PriceRefresh.Functions.Models;
using PriceRefresh.Functions.Storage;

namespace PriceRefresh.Functions.Orchestration.Activities;

public sealed class SaveSummaryActivity(ISummaryStore summaryStore)
{
    public const string Name = "SaveSummary";

    /// <summary>Saves the run summary, keyed by instance id (an upsert, so a retry does not duplicate it).</summary>
    [Function(Name)]
    public Task RunAsync([ActivityTrigger] RefreshSummary summary, FunctionContext context) =>
        summaryStore.SaveSummaryAsync(summary, context.CancellationToken);
}
