using Microsoft.DurableTask;
using PriceRefresh.Functions.Orchestration;
using PriceRefresh.Functions.Storage;
using PriceRefresh.Functions.Supplier;

namespace PriceRefresh.Functions.Tests.Orchestration;

public class TransientRetryTests
{
    [Fact]
    public void Retries_supplier_errors()
    {
        TransientRetry.IsTransient(Failure<SupplierApiException>()).Should().BeTrue();
    }

    [Fact]
    public void Retries_a_supplier_error_wrapped_in_another_failure()
    {
        var wrapped = Failure<InvalidOperationException>(inner: Failure<SupplierApiException>());

        TransientRetry.IsTransient(wrapped).Should().BeTrue();
    }

    [Fact]
    public void Retries_transient_storage_errors()
    {
        TransientRetry.IsTransient(Failure<TransientStorageException>()).Should().BeTrue();
    }

    [Fact]
    public void Does_not_retry_other_errors()
    {
        TransientRetry.IsTransient(Failure<NullReferenceException>()).Should().BeFalse();
        TransientRetry.IsTransient(null).Should().BeFalse();
    }

    [Fact]
    public void Uses_four_attempts_with_exponential_backoff()
    {
        var policy = TransientRetry.Options.Retry?.Policy;

        policy.Should().NotBeNull();
        policy!.MaxNumberOfAttempts.Should().Be(4);
        policy.FirstRetryInterval.Should().Be(TimeSpan.FromSeconds(2));
        policy.BackoffCoefficient.Should().Be(2.0);
        policy.MaxRetryInterval.Should().Be(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void The_policy_uses_the_transient_check_to_decide_on_retries()
    {
        // Without HandleFailure, Durable would retry every error, including bugs. HandleFailure has
        // no getter, so the test calls Handle, which Durable invokes with the failed activity's exception.
        var handle = TransientRetry.Options.Retry!.Policy!.Handle;

        handle(CoreFailure<SupplierApiException>()).Should().BeTrue();
        handle(CoreFailure<TransientStorageException>()).Should().BeTrue();
        handle(CoreFailure<NullReferenceException>()).Should().BeFalse();
    }

    private static DurableTask.Core.Exceptions.TaskFailedException CoreFailure<TException>()
        where TException : Exception =>
        new("activity failed")
        {
            FailureDetails = new DurableTask.Core.FailureDetails(
                typeof(TException).FullName!, "error", stackTrace: null, innerFailure: null, isNonRetriable: false),
        };

    private static TaskFailureDetails Failure<TException>(TaskFailureDetails? inner = null)
        where TException : Exception =>
        new(typeof(TException).FullName!, "error", StackTrace: null, InnerFailure: inner, Properties: null);
}
