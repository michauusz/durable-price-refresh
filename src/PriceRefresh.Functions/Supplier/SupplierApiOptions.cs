namespace PriceRefresh.Functions.Supplier;

/// <summary>Behaviour of the simulated supplier API. Bound from the "SupplierApi" configuration section.</summary>
public sealed class SupplierApiOptions
{
    public const string SectionName = "SupplierApi";

    /// <summary>Shortest simulated response time per call.</summary>
    public int MinDelayMilliseconds { get; set; } = 1000;

    /// <summary>Longest simulated response time per call.</summary>
    public int MaxDelayMilliseconds { get; set; } = 3000;

    /// <summary>Share of calls that fail with 429 or 503, from 0.0 to 1.0.</summary>
    public double FailureRate { get; set; } = 0.1;

    /// <summary>Optional seed for repeatable delays, failures and prices (useful in tests).</summary>
    public int? Seed { get; set; }
}
