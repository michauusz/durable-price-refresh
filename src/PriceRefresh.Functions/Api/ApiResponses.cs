using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker.Http;

namespace PriceRefresh.Functions.Api;

/// <summary>Small helpers that keep the JSON format and links the same in every endpoint.</summary>
public static class ApiResponses
{
    public const string RoutePrefix = "price-refresh";

    public static string StatusUrl(HttpRequestData request, string instanceId) =>
        $"{request.Url.GetLeftPart(UriPartial.Authority)}/api/{RoutePrefix}/{Uri.EscapeDataString(instanceId)}";

    public static string CancelUrl(HttpRequestData request, string instanceId) =>
        StatusUrl(request, instanceId) + "/cancel";

    /// <summary>Writes the body as camelCase JSON (System.Text.Json web defaults).</summary>
    public static async Task<HttpResponseData> JsonAsync(
        HttpRequestData request, HttpStatusCode statusCode, object body, string? location = null)
    {
        var response = request.CreateResponse(statusCode);
        response.Headers.Add("Content-Type", "application/json; charset=utf-8");

        if (location is not null)
        {
            response.Headers.Add("Location", location);
        }

        await JsonSerializer.SerializeAsync(
            response.Body, body, body.GetType(), JsonSerializerOptions.Web, request.FunctionContext.CancellationToken);

        return response;
    }

    public static Task<HttpResponseData> ErrorAsync(HttpRequestData request, HttpStatusCode statusCode, string error) =>
        JsonAsync(request, statusCode, new { error });
}
