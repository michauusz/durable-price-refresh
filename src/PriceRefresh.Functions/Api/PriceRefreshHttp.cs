using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PriceRefresh.Functions.Catalog;
using PriceRefresh.Functions.Models;
using PriceRefresh.Functions.Orchestration;

namespace PriceRefresh.Functions.Api;

/// <summary>
/// HTTP entry points for the price refresh. The work itself runs in the orchestrator,
/// so these functions only start it and return quickly.
/// </summary>
public sealed class PriceRefreshHttp(
    IProductCatalog catalog,
    IOptions<PriceRefreshOptions> refreshOptions,
    ILogger<PriceRefreshHttp> logger)
{
    private const string AllCategories = "all";

    [Function("StartPriceRefresh")]
    public async Task<HttpResponseData> StartAsync(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "price-refresh")] HttpRequestData request,
        [DurableClient] DurableTaskClient client)
    {
        var cancellationToken = request.FunctionContext.CancellationToken;

        PriceRefreshRequest body;
        try
        {
            body = await ReadBodyAsync(request, cancellationToken);
        }
        catch (JsonException)
        {
            return await BadRequestAsync(request, "The request body is not valid JSON.");
        }

        var requested = body.Categories ?? [];
        var unknown = requested
            .Where(c => !c.Equals(AllCategories, StringComparison.OrdinalIgnoreCase)
                        && !catalog.Categories.Contains(c, StringComparer.OrdinalIgnoreCase))
            .ToList();

        if (unknown.Count > 0)
        {
            return await BadRequestAsync(request, $"Unknown categories: {string.Join(", ", unknown)}.");
        }

        var options = refreshOptions.Value;
        var input = new PriceRefreshInput(
            NormalizeCategories(requested), options.BatchSize, options.MaxParallelBatches);

        var instanceId = await client.ScheduleNewOrchestrationInstanceAsync(
            nameof(PriceRefreshOrchestrator), input, cancellationToken);

        logger.LogInformation(
            "Started price refresh {InstanceId} for {Categories}", instanceId, string.Join(",", input.Categories));

        // 202 Accepted with a Location header and the built-in status, terminate and purge URLs.
        return await client.CreateCheckStatusResponseAsync(request, instanceId, cancellationToken);
    }

    private IReadOnlyList<string> NormalizeCategories(IReadOnlyList<string> requested)
    {
        var all = requested.Count == 0
                  || requested.Any(c => c.Equals(AllCategories, StringComparison.OrdinalIgnoreCase));

        return all
            ? catalog.Categories
            : requested.Select(c => c.ToLowerInvariant()).Distinct().Order().ToList();
    }

    private static async Task<PriceRefreshRequest> ReadBodyAsync(HttpRequestData request, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(request.Body);
        var json = await reader.ReadToEndAsync(cancellationToken);

        return string.IsNullOrWhiteSpace(json)
            ? new PriceRefreshRequest(Categories: null)
            : JsonSerializer.Deserialize<PriceRefreshRequest>(json, JsonSerializerOptions.Web)
              ?? new PriceRefreshRequest(Categories: null);
    }

    private async Task<HttpResponseData> BadRequestAsync(HttpRequestData request, string error)
    {
        var response = request.CreateResponse(HttpStatusCode.BadRequest);
        await response.WriteAsJsonAsync(
            new { error, validCategories = catalog.Categories }, request.FunctionContext.CancellationToken);
        return response;
    }
}
