using System.Net;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging.Abstractions;
using PriceRefresh.Functions.Api;
using PriceRefresh.Functions.Orchestration;

namespace PriceRefresh.Functions.Tests.Api;

public class StatusAndCancelTests
{
    private const string Url = "http://localhost:7071/api/price-refresh/id-1";

    private readonly DurableTaskClient _client = Substitute.For<DurableTaskClient>("test");
    private readonly PriceRefreshStatusHttp _function = new(NullLogger<PriceRefreshStatusHttp>.Instance);

    [Fact]
    public async Task Status_of_an_unknown_id_is_404()
    {
        GivenInstance(null);

        var response = await _function.GetStatusAsync(new FakeHttpRequestData("GET", Url), _client, "id-1");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Status_of_a_running_refresh_asks_the_client_to_poll_again()
    {
        GivenInstance(OrchestrationRuntimeStatus.Running);

        var response = await _function.GetStatusAsync(new FakeHttpRequestData("GET", Url), _client, "id-1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Header("Retry-After").Should().Be("5");
        response.Json().GetProperty("status").GetString().Should().Be("Running");
    }

    [Fact]
    public async Task Status_of_a_finished_refresh_has_no_retry_after()
    {
        GivenInstance(OrchestrationRuntimeStatus.Completed);

        var response = await _function.GetStatusAsync(new FakeHttpRequestData("GET", Url), _client, "id-1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Header("Retry-After").Should().BeNull();
    }

    [Fact]
    public async Task Cancel_terminates_a_running_refresh_and_returns_202()
    {
        GivenInstance(OrchestrationRuntimeStatus.Running);

        var response = await CancelAsync();

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        response.Header("Location").Should().Be(Url);
        await _client.Received(1).TerminateInstanceAsync("id-1", "Canceled by user request.", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(OrchestrationRuntimeStatus.Completed)]
    [InlineData(OrchestrationRuntimeStatus.Failed)]
    [InlineData(OrchestrationRuntimeStatus.Terminated)]
    public async Task Cancel_of_a_finished_refresh_is_a_conflict(OrchestrationRuntimeStatus status)
    {
        GivenInstance(status);

        var response = await CancelAsync();

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        await _client.DidNotReceive().TerminateInstanceAsync(Arg.Any<string>(), Arg.Any<object?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cancel_of_an_unknown_id_is_404()
    {
        GivenInstance(null);

        var response = await CancelAsync();

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await _client.DidNotReceive().TerminateInstanceAsync(Arg.Any<string>(), Arg.Any<object?>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("@entity@key")]
    [InlineData("line-break\n")]
    public async Task An_id_this_api_never_creates_is_404_and_does_not_reach_durable(string id)
    {
        var status = await _function.GetStatusAsync(new FakeHttpRequestData("GET", Url), _client, id);
        var cancel = await _function.CancelAsync(new FakeHttpRequestData("POST", Url), _client, id);

        status.StatusCode.Should().Be(HttpStatusCode.NotFound);
        cancel.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _client.ReceivedCalls().Should().BeEmpty();
    }

    private Task<Microsoft.Azure.Functions.Worker.Http.HttpResponseData> CancelAsync() =>
        _function.CancelAsync(new FakeHttpRequestData("POST", Url + "/cancel"), _client, "id-1");

    private void GivenInstance(OrchestrationRuntimeStatus? status)
    {
        var metadata = status is null
            ? null
            : new OrchestrationMetadata(nameof(PriceRefreshOrchestrator), "id-1") { RuntimeStatus = status.Value };

        _client.GetInstanceAsync("id-1", Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(metadata);
    }
}
