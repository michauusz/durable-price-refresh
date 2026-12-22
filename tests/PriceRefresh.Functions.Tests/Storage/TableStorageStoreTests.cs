using Azure;
using Azure.Data.Tables;
using PriceRefresh.Functions.Models;
using PriceRefresh.Functions.Storage;

namespace PriceRefresh.Functions.Tests.Storage;

/// <summary>
/// TableServiceClient and TableClient are substituted (Azure SDK clients have virtual methods for this),
/// so these tests check the store's own logic without a storage emulator.
/// </summary>
public class TableStorageStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly TableServiceClient _service = Substitute.For<TableServiceClient>();
    private readonly TableClient _prices = Substitute.For<TableClient>();
    private readonly TableClient _summaries = Substitute.For<TableClient>();
    private readonly List<List<TableTransactionAction>> _transactions = [];
    private readonly TableStorageStore _store;

    public TableStorageStoreTests()
    {
        _service.GetTableClient(TableStorageStore.PricesTableName).Returns(_prices);
        _service.GetTableClient(TableStorageStore.SummariesTableName).Returns(_summaries);
        _prices.SubmitTransactionAsync(
            Arg.Do<IEnumerable<TableTransactionAction>>(actions => _transactions.Add(actions.ToList())),
            Arg.Any<CancellationToken>());
        _store = new TableStorageStore(_service, new FixedTimeProvider(Now));
    }

    [Theory]
    [InlineData(0, true)]   // no response (network failure)
    [InlineData(408, true)]
    [InlineData(429, true)]
    [InlineData(500, true)]
    [InlineData(503, true)]
    [InlineData(400, false)]
    [InlineData(403, false)]
    [InlineData(404, false)]
    [InlineData(409, false)]
    public void Knows_which_status_codes_are_worth_retrying(int status, bool transient)
    {
        TableStorageStore.IsTransientStatus(status).Should().Be(transient);
    }

    [Fact]
    public async Task Saves_prices_in_one_transaction_per_category_as_exact_strings()
    {
        Product[] products =
        [
            new("SKU-1", "A", "books", 10.10m),
            new("SKU-2", "B", "toys", 20m),
            new("SKU-3", "C", "books", 0.1m),
        ];

        await _store.SavePricesAsync(products, TestContext.Current.CancellationToken);

        _transactions.Should().HaveCount(2);
        _transactions.Should().OnlyContain(t => t.Select(a => a.Entity.PartitionKey).Distinct().Count() == 1);
        var books = _transactions.Single(t => t[0].Entity.PartitionKey == "books");
        books.Select(a => a.Entity.RowKey).Should().Equal("SKU-1", "SKU-3");
        books.Should().OnlyContain(a => a.ActionType == TableTransactionActionType.UpsertReplace);
        ((TableEntity)books[0].Entity)["Price"].Should().Be("10.10");
        ((TableEntity)books[1].Entity)["Price"].Should().Be("0.1");
        ((TableEntity)books[0].Entity)["CheckedAt"].Should().Be(Now);
    }

    [Fact]
    public async Task Splits_a_category_into_transactions_of_at_most_100_operations()
    {
        await _store.SavePricesAsync(TestData.Products(250, category: "books"), TestContext.Current.CancellationToken);

        _transactions.Select(t => t.Count).Should().Equal(100, 100, 50);
    }

    [Fact]
    public async Task Turns_a_transient_storage_error_into_a_retryable_exception()
    {
        _summaries.UpsertEntityAsync(Arg.Any<TableEntity>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>())
            .Returns<Response>(_ => throw new RequestFailedException(503, "Server busy"));

        var act = () => _store.SaveSummaryAsync(Summary(), TestContext.Current.CancellationToken);

        var error = await act.Should().ThrowAsync<TransientStorageException>();
        error.Which.InnerException.Should().BeOfType<RequestFailedException>();
    }

    [Fact]
    public async Task Turns_throttling_during_a_price_transaction_into_a_retryable_exception()
    {
        _prices.SubmitTransactionAsync(Arg.Any<IEnumerable<TableTransactionAction>>(), Arg.Any<CancellationToken>())
            .Returns<Response<IReadOnlyList<Response>>>(_ => throw new RequestFailedException(429, "Too many requests"));

        var act = () => _store.SavePricesAsync(TestData.Products(3), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<TransientStorageException>();
    }

    [Fact]
    public async Task Turns_a_network_failure_after_the_sdk_retries_into_a_retryable_exception()
    {
        // What Azure SDK really throws when storage cannot be reached (checked against a closed port):
        // an AggregateException of the attempts, each a RequestFailedException with status 0.
        _summaries.UpsertEntityAsync(Arg.Any<TableEntity>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>())
            .Returns<Response>(_ => throw new AggregateException(
                "Retry failed after 3 tries.",
                new RequestFailedException(0, "Connection refused"),
                new RequestFailedException(0, "Connection refused"),
                new RequestFailedException(0, "Connection refused")));

        var act = () => _store.SaveSummaryAsync(Summary(), TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<TransientStorageException>())
            .Which.InnerException.Should().BeOfType<AggregateException>();
    }

    [Fact]
    public async Task Turns_repeated_network_timeouts_into_a_retryable_exception()
    {
        _summaries.UpsertEntityAsync(Arg.Any<TableEntity>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>())
            .Returns<Response>(_ => throw new AggregateException(new TaskCanceledException(), new TaskCanceledException()));

        var act = () => _store.SaveSummaryAsync(Summary(), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<TransientStorageException>();
    }

    [Fact]
    public async Task Does_not_retry_an_aggregate_that_contains_a_permanent_error()
    {
        _summaries.UpsertEntityAsync(Arg.Any<TableEntity>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>())
            .Returns<Response>(_ => throw new AggregateException(
                new RequestFailedException(0, "Connection refused"),
                new RequestFailedException(403, "Forbidden")));

        var act = () => _store.SaveSummaryAsync(Summary(), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<AggregateException>();
    }

    [Fact]
    public async Task Leaves_a_permanent_storage_error_as_it_is()
    {
        _summaries.UpsertEntityAsync(Arg.Any<TableEntity>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>())
            .Returns<Response>(_ => throw new RequestFailedException(403, "Forbidden"));

        var act = () => _store.SaveSummaryAsync(Summary(), TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<RequestFailedException>()).Which.Status.Should().Be(403);
    }

    [Fact]
    public async Task Saves_the_summary_keyed_by_instance_id()
    {
        await _store.SaveSummaryAsync(Summary(), TestContext.Current.CancellationToken);

        await _summaries.Received(1).UpsertEntityAsync(
            Arg.Is<TableEntity>(e => e.PartitionKey == TableStorageStore.SummaryPartitionKey
                                     && e.RowKey == "id-1"
                                     && (int)e["Updated"] == 7),
            TableUpdateMode.Replace,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Creates_the_table_once_and_tries_again_after_a_failed_attempt()
    {
        _summaries.CreateIfNotExistsAsync(Arg.Any<CancellationToken>())
            .Returns(
                _ => throw new RequestFailedException(503, "Storage starting"),
                _ => Task.FromResult<Response<Azure.Data.Tables.Models.TableItem>>(null!));
        var ct = TestContext.Current.CancellationToken;

        await FluentActions.Awaiting(() => _store.SaveSummaryAsync(Summary(), ct))
            .Should().ThrowAsync<TransientStorageException>();
        await _store.SaveSummaryAsync(Summary(), ct);
        await _store.SaveSummaryAsync(Summary(), ct);

        await _summaries.Received(2).CreateIfNotExistsAsync(Arg.Any<CancellationToken>());
        await _summaries.Received(2).UpsertEntityAsync(
            Arg.Any<TableEntity>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>());
    }

    private static RefreshSummary Summary() =>
        new("id-1", ["books"], Now.UtcDateTime, Now.UtcDateTime, 10, 7, 3, 0, 1, 0);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
