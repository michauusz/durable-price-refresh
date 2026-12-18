using System.Net;

namespace PriceRefresh.Functions.Supplier;

/// <summary>A transient error from the supplier API (429 Too Many Requests or 503 Service Unavailable).</summary>
public sealed class SupplierApiException(HttpStatusCode statusCode)
    : Exception($"Supplier API returned {(int)statusCode} {statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}
