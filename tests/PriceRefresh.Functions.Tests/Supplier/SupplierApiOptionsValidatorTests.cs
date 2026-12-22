using PriceRefresh.Functions.Supplier;

namespace PriceRefresh.Functions.Tests.Supplier;

public class SupplierApiOptionsValidatorTests
{
    private readonly SupplierApiOptionsValidator _validator = new();

    [Fact]
    public void Accepts_the_defaults()
    {
        _validator.Validate(null, new SupplierApiOptions()).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Accepts_zero_delays_and_the_failure_rate_limits()
    {
        var options = new SupplierApiOptions { MinDelayMilliseconds = 0, MaxDelayMilliseconds = 0, FailureRate = 1 };

        _validator.Validate(null, options).Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData(-1, 100, 0.1, "MinDelayMilliseconds must not be negative")]
    [InlineData(500, 100, 0.1, "MaxDelayMilliseconds must not be lower than MinDelayMilliseconds")]
    [InlineData(0, int.MaxValue, 0.1, "MaxDelayMilliseconds must be at most")]
    [InlineData(0, 100, 1.5, "FailureRate must be between 0 and 1")]
    [InlineData(0, 100, -0.1, "FailureRate must be between 0 and 1")]
    [InlineData(0, 100, double.NaN, "FailureRate must be between 0 and 1")]
    public void Rejects_settings_that_would_break_every_call(int minDelay, int maxDelay, double failureRate, string error)
    {
        var options = new SupplierApiOptions
        {
            MinDelayMilliseconds = minDelay,
            MaxDelayMilliseconds = maxDelay,
            FailureRate = failureRate,
        };

        var result = _validator.Validate(null, options);

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain(error);
    }
}
