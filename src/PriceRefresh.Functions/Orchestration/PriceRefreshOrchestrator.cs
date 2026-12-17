using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;

namespace PriceRefresh.Functions.Orchestration;

public static class PriceRefreshOrchestrator
{
    /// <summary>
    /// Coordinates the price refresh. For now it only completes, so the HTTP flow can be
    /// checked end to end. Activities, batching and progress come in the next steps.
    /// </summary>
    [Function(nameof(PriceRefreshOrchestrator))]
    public static Task<string> RunAsync([OrchestrationTrigger] TaskOrchestrationContext context)
    {
        return Task.FromResult("Price refresh is not implemented yet.");
    }
}
