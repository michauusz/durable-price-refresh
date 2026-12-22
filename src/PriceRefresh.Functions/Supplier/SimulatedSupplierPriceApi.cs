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
    private readonly Lock _randomLock = new();
    private readonly ILogger<SimulatedSupplierPriceApi> _logger;

    /// <remarks>
    /// Registered as a singleton, so one sequence of random numbers runs across all calls.
    /// (Created per call with a seed, every call would replay the same numbers: with an unlucky
    /// seed every call would fail, with a lucky one none would.) A seeded Random is not
    /// thread-safe and activities run in parallel, hence the lock.
    /// </remarks>
    public SimulatedSupplierPriceApi(IOptions<SupplierApiOptions> options, ILogger<SimulatedSupplierPriceApi> logger)
    {
        _options = options.Value;
        _random = _options.Seed is { } seed ? new Random(seed) : Random.Shared;
        _logger = logger;
    }

    public async Task<IReadOnlyList<SupplierPrice>> GetPricesAsync(
        IReadOnlyList<Product> products, CancellationToken cancellationToken)
    {
        int delay;
        bool fails;
        HttpStatusCode failureStatus;
        List<SupplierPrice> prices;

        lock (_randomLock)
        {
            delay = _random.Next(_options.MinDelayMilliseconds, _options.MaxDelayMilliseconds + 1);
            fails = _random.NextDouble() < _options.FailureRate;
            failureStatus = _random.Next(2) == 0 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.TooManyRequests;
            prices = products.Select(p => new SupplierPrice(p.Sku, NextPrice(p.Price))).ToList();
        }

        await Task.Delay(delay, cancellationToken);

        if (fails)
        {
            _logger.LogWarning(
                "Simulated supplier failure {StatusCode} for {Count} products", (int)failureStatus, products.Count);
            throw new SupplierApiException(failureStatus);
        }

        return prices;
    }

    // Call only while holding _randomLock.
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
