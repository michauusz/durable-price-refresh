using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Supplier;

/// <summary>
/// Stands in for a real supplier API: waits a random time, fails about 10% of calls
/// with 429 or 503, and otherwise returns prices that moved up to 10% or stayed the same.
/// </summary>
public sealed class SimulatedSupplierPriceApi : ISupplierPriceApi
{
    private const double ShareOfUnchangedPrices = 0.4;
    private const double MaxPriceChange = 0.10;

    private readonly SupplierApiOptions _options;
    private readonly Random _random;
    private readonly ILogger<SimulatedSupplierPriceApi> _logger;

    public SimulatedSupplierPriceApi(IOptions<SupplierApiOptions> options, ILogger<SimulatedSupplierPriceApi> logger)
    {
        _options = options.Value;
        // A seeded Random is not thread-safe, so the class is registered as transient.
        _random = _options.Seed is { } seed ? new Random(seed) : Random.Shared;
        _logger = logger;
    }

    public async Task<IReadOnlyList<SupplierPrice>> GetPricesAsync(
        IReadOnlyList<Product> products, CancellationToken cancellationToken)
    {
        var delay = _random.Next(_options.MinDelayMilliseconds, _options.MaxDelayMilliseconds + 1);
        await Task.Delay(delay, cancellationToken);

        if (_random.NextDouble() < _options.FailureRate)
        {
            var status = _random.Next(2) == 0 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.TooManyRequests;
            _logger.LogWarning("Simulated supplier failure {StatusCode} for {Count} products", (int)status, products.Count);
            throw new SupplierApiException(status);
        }

        return products.Select(p => new SupplierPrice(p.Sku, NextPrice(p.Price))).ToList();
    }

    private decimal NextPrice(decimal current)
    {
        if (_random.NextDouble() < ShareOfUnchangedPrices)
        {
            return current;
        }

        var change = (decimal)((_random.NextDouble() * 2 - 1) * MaxPriceChange);
        return Math.Max(0.01m, Math.Round(current * (1 + change), 2));
    }
}
