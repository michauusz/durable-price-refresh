using System.Net;
using System.Text.Json;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PriceRefresh.Functions.Api;
using PriceRefresh.Functions.Catalog;
using PriceRefresh.Functions.Models;
using PriceRefresh.Functions.Orchestration;

namespace PriceRefresh.Functions.Tests.Api;

public class StartPriceRefreshTests
{
    private const string Url = "http://localhost:7071/api/price-refresh";
    private const string InvalidBody =
        "The request body must be a JSON object with optional categories (a list or one name) and requestId (text).";

    private readonly DurableTaskClient _client = Substitute.For<DurableTaskClient>("test");
    private readonly PriceRefreshHttp _function = new(
        new FakeProductCatalog(productCount: 0),
        Options.Create(new PriceRefreshOptions { BatchSize = 20, MaxParallelBatches = 4 }),
        NullLogger<PriceRefreshHttp>.Instance);

    [Fact]
    public async Task Starts_a_new_refresh_and_returns_202_with_a_status_link()
    {
        ScheduleReturns("generated-id");

        var response = await StartAsync("""{"categories":["Toys","books","toys"]}""");

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        response.Header("Location").Should().Be(Url + "/generated-id");
        response.Header("Retry-After").Should().Be("5");
        response.Json().GetProperty("id").GetString().Should().Be("generated-id");
        // Without a requestId the function uses the overload without StartOrchestrationOptions.
        await _client.Received(1).ScheduleNewOrchestrationInstanceAsync(
            Arg.Is<TaskName>(n => n.Name == nameof(PriceRefreshOrchestrator)),
            new PriceRefreshInput(["books", "toys"], 20, 4).Matches(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_empty_body_refreshes_all_categories()
    {
        ScheduleReturns("generated-id");

        await StartAsync(body: null);

        await _client.Received(1).ScheduleNewOrchestrationInstanceAsync(
            Arg.Any<TaskName>(),
            Arg.Is<object?>(i => ((PriceRefreshInput)i!).Categories.Count == 6),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("""{"categories":"all"}""", 6)]
    [InlineData("""{"categories":"Books"}""", 1)]
    public async Task Accepts_one_category_name_instead_of_a_list(string body, int expectedCategories)
    {
        ScheduleReturns("generated-id");

        var response = await StartAsync(body);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        await _client.Received(1).ScheduleNewOrchestrationInstanceAsync(
            Arg.Any<TaskName>(),
            Arg.Is<object?>(i => ((PriceRefreshInput)i!).Categories.Count == expectedCategories),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Uses_an_instance_id_derived_from_the_request_id()
    {
        GivenNoInstance("price-refresh-req-1");
        ScheduleReturns("price-refresh-req-1");

        var response = await StartAsync("""{"categories":["books"],"requestId":"req-1"}""");

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        await _client.Received(1).ScheduleNewOrchestrationInstanceAsync(
            Arg.Any<TaskName>(),
            Arg.Any<object?>(),
            Arg.Is<StartOrchestrationOptions?>(o => o!.InstanceId == "price-refresh-req-1"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Asks_the_backend_to_treat_an_instance_in_any_status_as_a_duplicate()
    {
        GivenNoInstance("price-refresh-req-1");
        ScheduleReturns("price-refresh-req-1");
        StartOrchestrationOptions? options = null;
        _client.When(c => c.ScheduleNewOrchestrationInstanceAsync(
                Arg.Any<TaskName>(), Arg.Any<object?>(), Arg.Any<StartOrchestrationOptions?>(), Arg.Any<CancellationToken>()))
            .Do(call => options = call.ArgAt<StartOrchestrationOptions?>(2));

        await StartAsync("""{"categories":["books"],"requestId":"req-1"}""");

        // Without a finished status in this list, a duplicate start could replace a completed refresh.
        options!.DedupeStatuses.Should().BeEquivalentTo(
            Enum.GetValues<OrchestrationRuntimeStatus>().Select(s => s.ToString()));
    }

    [Fact]
    public async Task A_repeated_request_id_while_running_returns_202_and_the_existing_status()
    {
        GivenInstance("price-refresh-req-1", OrchestrationRuntimeStatus.Running, categories: ["books", "toys"]);

        var response = await StartAsync("""{"categories":["toys","Books"],"requestId":"req-1"}""");

        // Same contract as the first answer, so a client retrying its POST keeps polling.
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        response.Header("Location").Should().Be(Url + "/price-refresh-req-1");
        response.Header("Retry-After").Should().Be("5");
        response.Json().GetProperty("status").GetString().Should().Be("Running");
        await ShouldNotHaveScheduled();
    }

    [Fact]
    public async Task A_repeated_request_id_after_completion_returns_200_with_the_old_result()
    {
        GivenInstance("price-refresh-req-1", OrchestrationRuntimeStatus.Completed, categories: ["books"]);

        var response = await StartAsync("""{"categories":["books"],"requestId":"req-1"}""");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Header("Retry-After").Should().BeNull();
        response.Json().GetProperty("status").GetString().Should().Be("Completed");
        await ShouldNotHaveScheduled();
    }

    [Fact]
    public async Task A_repeated_request_id_with_other_categories_is_a_conflict()
    {
        GivenInstance("price-refresh-req-1", OrchestrationRuntimeStatus.Running, categories: ["books"]);

        var response = await StartAsync("""{"categories":["garden"],"requestId":"req-1"}""");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        await ShouldNotHaveScheduled();
    }

    [Fact]
    public async Task Losing_a_start_race_returns_the_instance_the_other_request_created()
    {
        var existing = Instance("price-refresh-req-1", OrchestrationRuntimeStatus.Pending, categories: ["books"]);
        _client.GetInstanceAsync("price-refresh-req-1", true, Arg.Any<CancellationToken>())
            .Returns((OrchestrationMetadata?)null, existing);
        _client.ScheduleNewOrchestrationInstanceAsync(
                Arg.Any<TaskName>(), Arg.Any<object?>(), Arg.Any<StartOrchestrationOptions?>(), Arg.Any<CancellationToken>())
            .Returns<string>(_ => throw new InvalidOperationException("An instance with this id already exists."));

        var response = await StartAsync("""{"categories":["books"],"requestId":"req-1"}""");

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        response.Json().GetProperty("status").GetString().Should().Be("Pending");
    }

    [Fact]
    public async Task A_start_failure_that_is_not_a_race_is_not_hidden()
    {
        GivenNoInstance("price-refresh-req-1");
        _client.ScheduleNewOrchestrationInstanceAsync(
                Arg.Any<TaskName>(), Arg.Any<object?>(), Arg.Any<StartOrchestrationOptions?>(), Arg.Any<CancellationToken>())
            .Returns<string>(_ => throw new InvalidOperationException("Storage is down."));

        var act = () => StartAsync("""{"categories":["books"],"requestId":"req-1"}""");

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Storage is down.");
    }

    [Theory]
    [InlineData("""{"categories":["books","cars"]}""", "Unknown categories: cars.")]
    [InlineData("""{"categories":["books",null]}""", "Categories must not contain empty values.")]
    [InlineData("""{"categories":["  "]}""", "Categories must not contain empty values.")]
    [InlineData("""{oops""", InvalidBody)]
    [InlineData("""["books"]""", InvalidBody)]
    [InlineData("""{"categories":5}""", InvalidBody)]
    [InlineData("""{"requestId":"line-break\n"}""", "requestId must have 1-64 characters: letters, digits, hyphens or underscores.")]
    [InlineData("""{"requestId":"has space"}""", "requestId must have 1-64 characters: letters, digits, hyphens or underscores.")]
    public async Task Rejects_invalid_requests_with_400_before_starting_anything(string body, string error)
    {
        var response = await StartAsync(body);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Json().GetProperty("error").GetString().Should().Be(error);
        await ShouldNotHaveScheduled();
        await _client.DidNotReceive().GetInstanceAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    private Task<Microsoft.Azure.Functions.Worker.Http.HttpResponseData> StartAsync(string? body) =>
        _function.StartAsync(new FakeHttpRequestData("POST", Url, body), _client);

    // The function calls one of two overloads (with or without StartOrchestrationOptions); set up both.
    private void ScheduleReturns(string instanceId)
    {
        _client.ScheduleNewOrchestrationInstanceAsync(Arg.Any<TaskName>(), Arg.Any<object?>(), Arg.Any<CancellationToken>())
            .Returns(instanceId);
        _client.ScheduleNewOrchestrationInstanceAsync(
                Arg.Any<TaskName>(), Arg.Any<object?>(), Arg.Any<StartOrchestrationOptions?>(), Arg.Any<CancellationToken>())
            .Returns(instanceId);
    }

    private void GivenNoInstance(string instanceId) =>
        _client.GetInstanceAsync(instanceId, true, Arg.Any<CancellationToken>()).Returns((OrchestrationMetadata?)null);

    private void GivenInstance(string instanceId, OrchestrationRuntimeStatus status, string[] categories) =>
        _client.GetInstanceAsync(instanceId, true, Arg.Any<CancellationToken>())
            .Returns(Instance(instanceId, status, categories));

    private static OrchestrationMetadata Instance(string instanceId, OrchestrationRuntimeStatus status, string[] categories) =>
        new(nameof(PriceRefreshOrchestrator), instanceId)
        {
            RuntimeStatus = status,
            // Durable stores the input with PascalCase names.
            SerializedInput = JsonSerializer.Serialize(new PriceRefreshInput(categories, 20, 4)),
        };

    private async Task ShouldNotHaveScheduled()
    {
        await _client.DidNotReceive().ScheduleNewOrchestrationInstanceAsync(
            Arg.Any<TaskName>(), Arg.Any<object?>(), Arg.Any<CancellationToken>());
        await _client.DidNotReceive().ScheduleNewOrchestrationInstanceAsync(
            Arg.Any<TaskName>(), Arg.Any<object?>(), Arg.Any<StartOrchestrationOptions?>(), Arg.Any<CancellationToken>());
    }
}

internal static class InputMatching
{
    /// <summary>Argument matcher that compares orchestration inputs by value, including the category list.</summary>
    public static object? Matches(this PriceRefreshInput expected) =>
        Arg.Is<object?>(actual => SameInput(actual as PriceRefreshInput, expected));

    private static bool SameInput(PriceRefreshInput? actual, PriceRefreshInput expected) =>
        actual is not null
        && actual.Categories.SequenceEqual(expected.Categories)
        && actual.BatchSize == expected.BatchSize
        && actual.MaxParallelBatches == expected.MaxParallelBatches;
}
