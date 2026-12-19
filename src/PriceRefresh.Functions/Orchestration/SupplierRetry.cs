using Microsoft.DurableTask;
using PriceRefresh.Functions.Supplier;

namespace PriceRefresh.Functions.Orchestration;

/// <summary>Retry settings for activities that call the supplier API.</summary>
public static class SupplierRetry
{
    public const int MaxAttempts = 4;

    /// <summary>
    /// Up to 4 attempts with exponential backoff: waits of 2 s, 4 s and 8 s (capped at 30 s).
    /// Only supplier errors (429/503) are retried; any other error is a bug and fails at once.
    /// The waits are durable timers, so the orchestrator is unloaded while it waits.
    /// </summary>
    public static TaskOptions Options { get; } = TaskOptions.FromRetryPolicy(
        new RetryPolicy(
            maxNumberOfAttempts: MaxAttempts,
            firstRetryInterval: TimeSpan.FromSeconds(2),
            backoffCoefficient: 2.0,
            maxRetryInterval: TimeSpan.FromSeconds(30))
        {
            HandleFailure = IsTransient,
        });

    /// <summary>True when the failure, or one of its inner failures, is a <see cref="SupplierApiException"/>.</summary>
    public static bool IsTransient(TaskFailureDetails? failure)
    {
        for (var current = failure; current is not null; current = current.InnerFailure)
        {
            if (current.IsCausedBy<SupplierApiException>())
            {
                return true;
            }
        }

        return false;
    }
}
