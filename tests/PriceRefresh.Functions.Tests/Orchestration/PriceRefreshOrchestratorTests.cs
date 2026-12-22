using Microsoft.DurableTask;
using PriceRefresh.Functions.Models;
using PriceRefresh.Functions.Orchestration;
using PriceRefresh.Functions.Orchestration.Activities;
using PriceRefresh.Functions.Supplier;

namespace PriceRefresh.Functions.Tests.Orchestration;

/// <summary>
/// Runs the orchestrator against a substituted TaskOrchestrationContext. Activities are not executed;
/// the test decides what each activity call returns and when it completes.
/// </summary>
public class PriceRefreshOrchestratorTests
{
    private static readonly DateTime StartedAt = new(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime CompletedAt = StartedAt.AddSeconds(30);

    private readonly TaskOrchestrationContext _context = Substitute.For<TaskOrchestrationContext>();
    private readonly List<RefreshProgress> _statuses = [];

    public PriceRefreshOrchestratorTests()
    {
        _context.InstanceId.Returns("test-instance");
        _context.CurrentUtcDateTime.Returns(StartedAt, CompletedAt);
        _context.When(c => c.SetCustomStatus(Arg.Any<object?>()))
            .Do(call => _statuses.Add((RefreshProgress)call.Arg<object?>()!));
    }

    [Fact]
    public async Task Never_runs_more_batches_at_once_than_allowed()
    {
        GivenInput(products: 10, batchSize: 2, maxParallelBatches: 2);
        var pending = new Queue<(PriceBatch Batch, TaskCompletionSource<BatchResult> Completion)>();
        int running = 0, maxRunning = 0, started = 0;

        RefreshPriceBatchCalls().Returns(call =>
        {
            var completion = new TaskCompletionSource<BatchResult>();
            started++;
            maxRunning = Math.Max(maxRunning, ++running);
            pending.Enqueue(((PriceBatch)call.ArgAt<object?>(1)!, completion));
            return completion.Task;
        });

        var run = PriceRefreshOrchestrator.RunAsync(_context);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!run.IsCompleted)
        {
            timeout.Token.ThrowIfCancellationRequested();
            if (pending.TryDequeue(out var next))
            {
                running--;
                next.Completion.SetResult(BatchResult.Succeeded(next.Batch.BatchNumber, next.Batch.Products.Count, updated: 1));
            }
            else
            {
                await Task.Yield();
            }
        }

        var summary = await run;
        started.Should().Be(5);
        maxRunning.Should().Be(2);
        summary.Batches.Should().Be(5);
    }

    [Fact]
    public async Task Counts_every_batch_once_when_batches_finish_out_of_order()
    {
        GivenInput(products: 10, batchSize: 2, maxParallelBatches: 3);
        var pending = new List<(PriceBatch Batch, TaskCompletionSource<BatchResult> Completion)>();

        RefreshPriceBatchCalls().Returns(call =>
        {
            var completion = new TaskCompletionSource<BatchResult>();
            pending.Add(((PriceBatch)call.ArgAt<object?>(1)!, completion));
            return completion.Task;
        });

        var run = PriceRefreshOrchestrator.RunAsync(_context);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!run.IsCompleted)
        {
            timeout.Token.ThrowIfCancellationRequested();
            if (pending.Count > 0)
            {
                // The newest batch finishes first. Each batch reports a different number of updates,
                // so a batch counted twice (or not at all) changes the total.
                var (batch, completion) = pending[^1];
                pending.RemoveAt(pending.Count - 1);
                completion.SetResult(BatchResult.Succeeded(batch.BatchNumber, batch.Products.Count, updated: batch.BatchNumber));
            }
            else
            {
                await Task.Yield();
            }
        }

        var summary = await run;
        summary.Should().BeEquivalentTo(new { TotalProducts = 10, Updated = 1 + 2 + 3 + 4 + 5, Batches = 5 });
        _statuses[^1].Should().Be(new RefreshProgress(Total: 10, Processed: 10, Failed: 0));
    }

    [Fact]
    public async Task With_no_products_saves_an_empty_summary_without_calling_the_supplier()
    {
        GivenInput(products: 0, batchSize: 20, maxParallelBatches: 4);

        var summary = await PriceRefreshOrchestrator.RunAsync(_context);

        summary.Should().BeEquivalentTo(new { TotalProducts = 0, Batches = 0, Failed = 0 });
        _statuses.Should().Equal(RefreshProgress.Start(0));
        await RefreshPriceBatchCallsReceived(0);
        await _context.Received(1).CallActivityAsync(
            Arg.Is<TaskName>(n => n.Name == SaveSummaryActivity.Name), summary, Arg.Any<TaskOptions?>());
    }

    [Fact]
    public async Task A_failed_batch_is_counted_and_the_refresh_goes_on()
    {
        GivenInput(products: 25, batchSize: 10, maxParallelBatches: 4);
        RefreshPriceBatchCalls().Returns(call =>
        {
            var batch = (PriceBatch)call.ArgAt<object?>(1)!;
            return batch.BatchNumber == 2
                ? Task.FromException<BatchResult>(SupplierFailure())
                : Task.FromResult(BatchResult.Succeeded(batch.BatchNumber, batch.Products.Count, updated: batch.Products.Count));
        });

        var summary = await PriceRefreshOrchestrator.RunAsync(_context);

        summary.Should().BeEquivalentTo(new
        {
            TotalProducts = 25,
            Updated = 15,
            Failed = 10,
            Batches = 3,
            FailedBatches = 1,
        });
    }

    [Fact]
    public async Task A_permanent_batch_error_fails_the_refresh_instead_of_hiding_it()
    {
        GivenInput(products: 25, batchSize: 10, maxParallelBatches: 4);
        RefreshPriceBatchCalls().Returns(call =>
        {
            var batch = (PriceBatch)call.ArgAt<object?>(1)!;
            return batch.BatchNumber == 2
                ? Task.FromException<BatchResult>(Failure<UnauthorizedAccessException>("403 from storage"))
                : Task.FromResult(BatchResult.Succeeded(batch.BatchNumber, batch.Products.Count, updated: 0));
        });

        var act = () => PriceRefreshOrchestrator.RunAsync(_context);

        // The orchestration ends as Failed with this message, which the status endpoint shows.
        (await act.Should().ThrowAsync<TaskFailedException>())
            .Which.FailureDetails.ErrorMessage.Should().Be("403 from storage");
        await _context.DidNotReceive().CallActivityAsync(
            Arg.Is<TaskName>(n => n.Name == SaveSummaryActivity.Name), Arg.Any<object?>(), Arg.Any<TaskOptions?>());
    }

    [Fact]
    public async Task Reports_progress_at_the_start_and_after_every_batch()
    {
        GivenInput(products: 30, batchSize: 10, maxParallelBatches: 2);
        SucceedAllBatches();

        await PriceRefreshOrchestrator.RunAsync(_context);

        _statuses.Should().HaveCount(4);
        _statuses[0].Should().Be(RefreshProgress.Start(30));
        _statuses.Select(s => s.Processed).Should().BeInAscendingOrder();
        _statuses[^1].Should().Be(new RefreshProgress(Total: 30, Processed: 30, Failed: 0));
    }

    [Fact]
    public async Task Calls_the_supplier_activity_with_the_retry_policy()
    {
        GivenInput(products: 30, batchSize: 10, maxParallelBatches: 4);
        SucceedAllBatches();

        await PriceRefreshOrchestrator.RunAsync(_context);

        await _context.Received(3).CallActivityAsync<BatchResult>(
            Arg.Is<TaskName>(n => n.Name == RefreshPriceBatchActivity.Name),
            Arg.Any<object?>(),
            TransientRetry.Options);
    }

    [Fact]
    public async Task Saves_the_summary_with_retries_and_returns_it_with_times_from_the_context()
    {
        GivenInput(products: 5, batchSize: 10, maxParallelBatches: 4);
        SucceedAllBatches();

        var summary = await PriceRefreshOrchestrator.RunAsync(_context);

        summary.Should().BeEquivalentTo(new
        {
            InstanceId = "test-instance",
            Categories = new[] { "books" },
            StartedAtUtc = StartedAt,
            CompletedAtUtc = CompletedAt,
            TotalProducts = 5,
        });
        await _context.Received(1).CallActivityAsync(
            Arg.Is<TaskName>(n => n.Name == SaveSummaryActivity.Name),
            summary,
            TransientRetry.Options);
    }

    [Fact]
    public async Task Fails_fast_without_input()
    {
        _context.GetInput<PriceRefreshInput>().Returns((PriceRefreshInput?)null);

        var act = () => PriceRefreshOrchestrator.RunAsync(_context);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    private void GivenInput(int products, int batchSize, int maxParallelBatches)
    {
        _context.GetInput<PriceRefreshInput>().Returns(new PriceRefreshInput(["books"], batchSize, maxParallelBatches));
        _context.CallActivityAsync<IReadOnlyList<Product>>(
                Arg.Is<TaskName>(n => n.Name == GetProductsActivity.Name), Arg.Any<object?>(), Arg.Any<TaskOptions?>())
            .Returns(TestData.Products(products));
    }

    private Task<BatchResult> RefreshPriceBatchCalls() =>
        _context.CallActivityAsync<BatchResult>(
            Arg.Is<TaskName>(n => n.Name == RefreshPriceBatchActivity.Name), Arg.Any<object?>(), Arg.Any<TaskOptions?>());

    private Task<BatchResult> RefreshPriceBatchCallsReceived(int count) =>
        _context.Received(count).CallActivityAsync<BatchResult>(
            Arg.Is<TaskName>(n => n.Name == RefreshPriceBatchActivity.Name), Arg.Any<object?>(), Arg.Any<TaskOptions?>());

    private void SucceedAllBatches() =>
        RefreshPriceBatchCalls().Returns(call =>
        {
            var batch = (PriceBatch)call.ArgAt<object?>(1)!;
            return Task.FromResult(BatchResult.Succeeded(batch.BatchNumber, batch.Products.Count, updated: 0));
        });

    private static TaskFailedException SupplierFailure() =>
        Failure<SupplierApiException>("Supplier API returned 503.");

    private static TaskFailedException Failure<TException>(string message)
        where TException : Exception =>
        new(
            RefreshPriceBatchActivity.Name,
            taskId: 0,
            new TaskFailureDetails(typeof(TException).FullName!, message, null, null, null));
}
