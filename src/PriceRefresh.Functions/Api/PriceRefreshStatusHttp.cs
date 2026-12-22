using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;

namespace PriceRefresh.Functions.Api;

/// <summary>Status and cancellation of a running or finished price refresh.</summary>
public sealed class PriceRefreshStatusHttp(ILogger<PriceRefreshStatusHttp> logger)
{
    private const string CancelReason = "Canceled by user request.";

    /// <summary>200 with the status, progress and (when finished) the result; 404 if the id is unknown.</summary>
    [Function("GetPriceRefreshStatus")]
    public async Task<HttpResponseData> GetStatusAsync(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = ApiResponses.RoutePrefix + "/{id}")] HttpRequestData request,
        [DurableClient] DurableTaskClient client,
        string id)
    {
        var metadata = InstanceIds.IsWellFormed(id)
            ? await client.GetInstanceAsync(id, getInputsAndOutputs: true, request.FunctionContext.CancellationToken)
            : null;
        if (metadata is null)
        {
            return await ApiResponses.ErrorAsync(request, HttpStatusCode.NotFound, $"Price refresh {id} was not found.");
        }

        var status = PriceRefreshStatus.From(
            metadata, ApiResponses.StatusUrl(request, id), ApiResponses.CancelUrl(request, id));

        var response = await ApiResponses.JsonAsync(request, HttpStatusCode.OK, status);
        if (!metadata.IsCompleted)
        {
            response.Headers.Add("Retry-After", "5");
        }

        return response;
    }

    /// <summary>
    /// Terminates the orchestration. 202 because termination is a message the orchestration
    /// handles shortly after; 409 if the refresh already finished; 404 if the id is unknown.
    /// </summary>
    [Function("CancelPriceRefresh")]
    public async Task<HttpResponseData> CancelAsync(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = ApiResponses.RoutePrefix + "/{id}/cancel")] HttpRequestData request,
        [DurableClient] DurableTaskClient client,
        string id)
    {
        var cancellationToken = request.FunctionContext.CancellationToken;

        var metadata = InstanceIds.IsWellFormed(id)
            ? await client.GetInstanceAsync(id, getInputsAndOutputs: false, cancellationToken)
            : null;
        if (metadata is null)
        {
            return await ApiResponses.ErrorAsync(request, HttpStatusCode.NotFound, $"Price refresh {id} was not found.");
        }

        if (metadata.IsCompleted)
        {
            return await ApiResponses.ErrorAsync(
                request,
                HttpStatusCode.Conflict,
                $"Price refresh {id} already finished with status {PriceRefreshStatus.ToStatus(metadata.RuntimeStatus)}.");
        }

        // Stops the orchestration at its next step. Activities already running finish,
        // but their results are discarded; prices they saved stay saved.
        // If the refresh finishes between the check above and this call, Durable ignores the
        // terminate request; the client still gets 202 and sees the real final status when it polls.
        await client.TerminateInstanceAsync(id, CancelReason, cancellationToken);
        logger.LogInformation("Cancel requested for price refresh {InstanceId}", id);

        var statusUrl = ApiResponses.StatusUrl(request, id);
        return await ApiResponses.JsonAsync(
            request,
            HttpStatusCode.Accepted,
            new { id, message = "Cancellation requested. Poll the status link to see it applied." },
            location: statusUrl);
    }
}
