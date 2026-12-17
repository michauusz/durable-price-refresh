using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;
using PriceRefresh.Functions.Orchestration;

namespace PriceRefresh.Functions.Api;

/// <summary>
/// HTTP entry points for the price refresh. The work itself runs in the orchestrator,
/// so these functions only start it and return quickly.
/// </summary>
public sealed class PriceRefreshHttp(ILogger<PriceRefreshHttp> logger)
{
    [Function("StartPriceRefresh")]
    public async Task<HttpResponseData> StartAsync(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "price-refresh")] HttpRequestData request,
        [DurableClient] DurableTaskClient client)
    {
        var instanceId = await client.ScheduleNewOrchestrationInstanceAsync(
            nameof(PriceRefreshOrchestrator),
            cancellation: request.FunctionContext.CancellationToken);

        logger.LogInformation("Started price refresh orchestration {InstanceId}", instanceId);

        // 202 Accepted with a Location header and the built-in status, terminate and purge URLs.
        return await client.CreateCheckStatusResponseAsync(
            request, instanceId, request.FunctionContext.CancellationToken);
    }
}
