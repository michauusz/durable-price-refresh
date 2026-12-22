using System.Text.Json;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using PriceRefresh.Functions.Api;
using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Tests.Api;

public class PriceRefreshStatusTests
{
    private const string StatusUrl = "http://localhost/api/price-refresh/id-1";
    private const string CancelUrl = StatusUrl + "/cancel";

    // Durable serializes with PascalCase names; the mapper must read that.
    private static readonly JsonSerializerOptions DurableJson = new();

    [Theory]
    [InlineData(OrchestrationRuntimeStatus.Pending, "Pending")]
    [InlineData(OrchestrationRuntimeStatus.Running, "Running")]
    [InlineData(OrchestrationRuntimeStatus.Completed, "Completed")]
    [InlineData(OrchestrationRuntimeStatus.Failed, "Failed")]
    [InlineData(OrchestrationRuntimeStatus.Terminated, "Canceled")]
    [InlineData(OrchestrationRuntimeStatus.Suspended, "Suspended")]
    public void Maps_runtime_status_to_a_readable_status(OrchestrationRuntimeStatus runtimeStatus, string expected)
    {
        PriceRefreshStatus.ToStatus(runtimeStatus).Should().Be(expected);
    }

    [Fact]
    public void A_running_refresh_shows_progress_and_can_be_canceled()
    {
        var metadata = Metadata(OrchestrationRuntimeStatus.Running, customStatus: JsonSerializer.Serialize(new RefreshProgress(300, 80, 20), DurableJson));

        var status = PriceRefreshStatus.From(metadata, StatusUrl, CancelUrl);

        status.Status.Should().Be("Running");
        status.Progress.Should().Be(new RefreshProgress(300, 80, 20));
        status.Result.Should().BeNull();
        status.Links.Should().Be(new PriceRefreshLinks(StatusUrl, CancelUrl));
    }

    [Fact]
    public void A_plain_text_cancel_reason_from_outside_this_api_is_shown_as_is()
    {
        // Built-in Durable endpoints or the func CLI may store the reason without JSON quotes.
        var metadata = Metadata(OrchestrationRuntimeStatus.Terminated, output: "stopped by operator");

        var status = PriceRefreshStatus.From(metadata, StatusUrl, CancelUrl);

        status.CancelReason.Should().Be("stopped by operator");
    }

    [Fact]
    public void Values_with_an_unexpected_shape_are_left_out_instead_of_failing()
    {
        var metadata = Metadata(OrchestrationRuntimeStatus.Completed, customStatus: "not json", output: "[1,2,3]");

        var status = PriceRefreshStatus.From(metadata, StatusUrl, CancelUrl);

        status.Status.Should().Be("Completed");
        status.Progress.Should().BeNull();
        status.Result.Should().BeNull();
    }

    [Fact]
    public void A_pending_refresh_has_no_progress_yet()
    {
        var status = PriceRefreshStatus.From(Metadata(OrchestrationRuntimeStatus.Pending), StatusUrl, CancelUrl);

        status.Status.Should().Be("Pending");
        status.Progress.Should().BeNull();
        status.Links.Cancel.Should().Be(CancelUrl);
    }

    [Fact]
    public void A_failed_refresh_shows_the_reason_that_the_storage_backend_keeps_in_the_output()
    {
        // Captured from a real run with a wrong storage key; FailureDetails was null.
        const string output = """
            Microsoft.DurableTask.TaskFailedException: Task 'RefreshPriceBatch' (#3) failed with an unhandled exception: Service request failed.
            Status: 403 (Forbidden)

            Headers:
            Server: Azurite-Table/3.38.0
            """;

        var status = PriceRefreshStatus.From(
            Metadata(OrchestrationRuntimeStatus.Failed, output: output), StatusUrl, CancelUrl);

        status.Error.Should().EndWith("Service request failed. Status: 403 (Forbidden)");
    }

    [Fact]
    public void A_failed_refresh_does_not_show_the_stack_trace()
    {
        var metadata = Metadata(
            OrchestrationRuntimeStatus.Failed, output: "System.InvalidOperationException: Broken\r\n   at Some.Method()");

        var status = PriceRefreshStatus.From(metadata, StatusUrl, CancelUrl);

        status.Error.Should().Be("System.InvalidOperationException: Broken");
    }

    [Fact]
    public void A_failed_refresh_without_details_still_has_an_error_message()
    {
        var status = PriceRefreshStatus.From(Metadata(OrchestrationRuntimeStatus.Failed), StatusUrl, CancelUrl);

        status.Error.Should().Be("The refresh failed.");
    }

    [Fact]
    public void A_completed_refresh_shows_the_result_and_no_cancel_link()
    {
        var summary = new RefreshSummary(
            "id-1", ["books"], DateTime.UtcNow, DateTime.UtcNow, 51, 30, 21, 0, 3, 0);
        var metadata = Metadata(OrchestrationRuntimeStatus.Completed, output: JsonSerializer.Serialize(summary, DurableJson));

        var status = PriceRefreshStatus.From(metadata, StatusUrl, CancelUrl);

        status.Status.Should().Be("Completed");
        status.Result.Should().BeEquivalentTo(summary);
        status.Links.Cancel.Should().BeNull();
    }

    [Fact]
    public void A_failed_refresh_shows_the_error()
    {
        var metadata = Metadata(OrchestrationRuntimeStatus.Failed, failure: new TaskFailureDetails("System.Exception", "Catalog unavailable", null, null, null));

        var status = PriceRefreshStatus.From(metadata, StatusUrl, CancelUrl);

        status.Status.Should().Be("Failed");
        status.Error.Should().Be("Catalog unavailable");
        status.Result.Should().BeNull();
    }

    [Fact]
    public void A_terminated_refresh_is_shown_as_canceled_with_its_reason()
    {
        var metadata = Metadata(OrchestrationRuntimeStatus.Terminated, output: JsonSerializer.Serialize("Canceled by user request."));

        var status = PriceRefreshStatus.From(metadata, StatusUrl, CancelUrl);

        status.Status.Should().Be("Canceled");
        status.CancelReason.Should().Be("Canceled by user request.");
        status.Result.Should().BeNull();
        status.Links.Cancel.Should().BeNull();
    }

    private static OrchestrationMetadata Metadata(
        OrchestrationRuntimeStatus runtimeStatus,
        string? customStatus = null,
        string? output = null,
        TaskFailureDetails? failure = null) =>
        new("PriceRefreshOrchestrator", "id-1")
        {
            RuntimeStatus = runtimeStatus,
            CreatedAt = DateTimeOffset.UtcNow,
            LastUpdatedAt = DateTimeOffset.UtcNow,
            SerializedCustomStatus = customStatus,
            SerializedOutput = output,
            FailureDetails = failure,
        };
}
