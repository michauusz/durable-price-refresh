using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PriceRefresh.Functions.Catalog;
using PriceRefresh.Functions.Models;
using PriceRefresh.Functions.Orchestration;

namespace PriceRefresh.Functions.Api;

/// <summary>
/// Starts a price refresh. The work itself runs in the orchestrator, so this function only
/// validates the request, starts (or finds) the orchestration and returns quickly.
/// </summary>
public sealed class PriceRefreshHttp(
    IProductCatalog catalog,
    IOptions<PriceRefreshOptions> refreshOptions,
    ILogger<PriceRefreshHttp> logger)
{
    private const string AllCategories = "all";

    // Every status counts as "already exists", so a duplicate start never replaces an instance.
    private static readonly OrchestrationRuntimeStatus[] AllStatuses = Enum.GetValues<OrchestrationRuntimeStatus>();

    /// <summary>
    /// 202 Accepted for a new refresh. With a requestId that was already used, the status of the
    /// existing refresh: 202 while it still runs (the client keeps polling), 200 once it finished,
    /// or 409 Conflict if that requestId was used for other categories.
    /// </summary>
    [Function("StartPriceRefresh")]
    public async Task<HttpResponseData> StartAsync(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = ApiResponses.RoutePrefix)] HttpRequestData request,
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
            return await BadRequestAsync(request, "The request body must be a JSON object with optional categories (a list or one name) and requestId (text).");
        }

        var requested = body.Categories ?? [];
        // JSON nullability is not enforced, so ["books", null] or ["  "] can arrive here.
        if (requested.Any(string.IsNullOrWhiteSpace))
        {
            return await BadRequestAsync(request, "Categories must not contain empty values.");
        }

        var unknown = requested
            .Where(c => !c.Equals(AllCategories, StringComparison.OrdinalIgnoreCase)
                        && !catalog.Categories.Contains(c, StringComparer.OrdinalIgnoreCase))
            .ToList();

        if (unknown.Count > 0)
        {
            return await BadRequestAsync(request, $"Unknown categories: {string.Join(", ", unknown)}.");
        }

        string? instanceId = null;
        if (body.RequestId is not null && !InstanceIds.TryFromRequestId(body.RequestId, out instanceId))
        {
            return await BadRequestAsync(request, "requestId must have 1-64 characters: letters, digits, hyphens or underscores.");
        }

        var options = refreshOptions.Value;
        var input = new PriceRefreshInput(
            NormalizeCategories(requested), options.BatchSize, options.MaxParallelBatches);

        if (instanceId is null)
        {
            instanceId = await client.ScheduleNewOrchestrationInstanceAsync(
                nameof(PriceRefreshOrchestrator), input, cancellationToken);
            return await AcceptedAsync(request, instanceId, input);
        }

        // Idempotent start: the same requestId always maps to the same instance id.
        var existing = await client.GetInstanceAsync(instanceId, getInputsAndOutputs: true, cancellationToken);
        if (existing is not null)
        {
            return await ExistingAsync(request, existing, input);
        }

        try
        {
            await client.ScheduleNewOrchestrationInstanceAsync(
                nameof(PriceRefreshOrchestrator),
                input,
                new StartOrchestrationOptions(instanceId).WithDedupeStatuses(AllStatuses),
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Two requests with the same requestId can both pass the check above. If the other one
            // won the race, the instance exists now and this request gets its status.
            existing = await client.GetInstanceAsync(instanceId, getInputsAndOutputs: true, cancellationToken);
            if (existing is null)
            {
                throw;
            }

            logger.LogInformation(ex, "Price refresh {InstanceId} was started by a concurrent request", instanceId);
            return await ExistingAsync(request, existing, input);
        }

        return await AcceptedAsync(request, instanceId, input);
    }

    private async Task<HttpResponseData> AcceptedAsync(HttpRequestData request, string instanceId, PriceRefreshInput input)
    {
        logger.LogInformation(
            "Started price refresh {InstanceId} for {Categories}", instanceId, string.Join(",", input.Categories));

        var statusUrl = ApiResponses.StatusUrl(request, instanceId);
        var body = new
        {
            id = instanceId,
            status = PriceRefreshStatus.Pending,
            links = new PriceRefreshLinks(statusUrl, ApiResponses.CancelUrl(request, instanceId)),
        };

        var response = await ApiResponses.JsonAsync(request, HttpStatusCode.Accepted, body, location: statusUrl);
        // Tells polling clients how long to wait before asking for the status.
        response.Headers.Add("Retry-After", "5");
        return response;
    }

    private async Task<HttpResponseData> ExistingAsync(
        HttpRequestData request, OrchestrationMetadata existing, PriceRefreshInput input)
    {
        var existingInput = string.IsNullOrEmpty(existing.SerializedInput)
            ? null
            : JsonSerializer.Deserialize<PriceRefreshInput>(existing.SerializedInput, JsonSerializerOptions.Web);

        if (existingInput is null || !existingInput.Categories.SequenceEqual(input.Categories))
        {
            return await ApiResponses.ErrorAsync(
                request,
                HttpStatusCode.Conflict,
                "This requestId was already used for a refresh of other categories. Use a new requestId.");
        }

        logger.LogInformation("Duplicate start for {InstanceId}; returning its status", existing.InstanceId);

        var statusUrl = ApiResponses.StatusUrl(request, existing.InstanceId);
        var status = PriceRefreshStatus.From(existing, statusUrl, ApiResponses.CancelUrl(request, existing.InstanceId));

        // A client that retries its POST after a timeout must see the same contract as the first
        // answer: 202 + Location + Retry-After while the work runs, 200 only when it is done.
        if (existing.IsCompleted)
        {
            return await ApiResponses.JsonAsync(request, HttpStatusCode.OK, status, location: statusUrl);
        }

        var response = await ApiResponses.JsonAsync(request, HttpStatusCode.Accepted, status, location: statusUrl);
        response.Headers.Add("Retry-After", "5");
        return response;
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

    private Task<HttpResponseData> BadRequestAsync(HttpRequestData request, string error) =>
        ApiResponses.JsonAsync(request, HttpStatusCode.BadRequest, new { error, validCategories = catalog.Categories });
}
