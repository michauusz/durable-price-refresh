using Microsoft.Extensions.Options;

namespace PriceRefresh.Functions.Supplier;

/// <summary>
/// Checks the simulated supplier settings when the app starts. Without it, a bad value
/// (for example MinDelay above MaxDelay) would make every batch fail at run time instead.
/// </summary>
public sealed class SupplierApiOptionsValidator : IValidateOptions<SupplierApiOptions>
{
    public const int MaxDelayLimitMilliseconds = 60_000;

    public ValidateOptionsResult Validate(string? name, SupplierApiOptions options)
    {
        var errors = new List<string>();

        if (options.MinDelayMilliseconds < 0)
        {
            errors.Add("SupplierApi:MinDelayMilliseconds must not be negative.");
        }

        if (options.MaxDelayMilliseconds < options.MinDelayMilliseconds)
        {
            errors.Add("SupplierApi:MaxDelayMilliseconds must not be lower than MinDelayMilliseconds.");
        }

        if (options.MaxDelayMilliseconds > MaxDelayLimitMilliseconds)
        {
            errors.Add($"SupplierApi:MaxDelayMilliseconds must be at most {MaxDelayLimitMilliseconds}.");
        }

        if (options.FailureRate is < 0 or > 1 || double.IsNaN(options.FailureRate))
        {
            errors.Add("SupplierApi:FailureRate must be between 0 and 1.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
