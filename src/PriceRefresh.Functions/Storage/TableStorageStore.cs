using System.Globalization;
using Azure;
using Azure.Data.Tables;
using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Storage;

/// <summary>
/// Saves prices and run summaries in Azure Table Storage (Azurite locally).
/// Every write is an upsert keyed by SKU or instance id, so repeating it is harmless.
/// </summary>
public sealed class TableStorageStore(TableServiceClient serviceClient, TimeProvider timeProvider)
    : IPriceStore, ISummaryStore
{
    public const string PricesTableName = "ProductPrices";
    public const string SummariesTableName = "PriceRefreshSummaries";
    public const string SummaryPartitionKey = "PriceRefresh";

    // Table Storage allows at most 100 operations per transaction, all in one partition.
    private const int MaxTransactionSize = 100;

    private Task<TableClient>? _pricesTable;
    private Task<TableClient>? _summariesTable;

    public Task SavePricesAsync(IReadOnlyList<Product> refreshedProducts, CancellationToken cancellationToken) =>
        WithTransientErrorsMappedAsync(() => SavePricesCoreAsync(refreshedProducts, cancellationToken));

    public Task SaveSummaryAsync(RefreshSummary summary, CancellationToken cancellationToken) =>
        WithTransientErrorsMappedAsync(() => SaveSummaryCoreAsync(summary, cancellationToken));

    /// <summary>
    /// Status codes worth retrying later: timeout, throttling, server errors, and 0, which
    /// Azure SDK uses when no HTTP response arrived (network failure).
    /// </summary>
    public static bool IsTransientStatus(int status) =>
        status is 0 or 408 or 429 or >= 500;

    /// <summary>
    /// True for storage errors worth retrying later. When Azure SDK runs out of retries on
    /// network failures or timeouts it throws an AggregateException of the attempts
    /// ("Retry failed after N tries"), not a RequestFailedException, so both shapes are checked.
    /// </summary>
    public static bool IsTransient(Exception exception) => exception switch
    {
        RequestFailedException failed => IsTransientStatus(failed.Status),
        AggregateException aggregate => aggregate.InnerExceptions.Count > 0
                                        && aggregate.InnerExceptions.All(IsTransientAttempt),
        _ => false,
    };

    // One failed attempt inside the SDK's AggregateException. A TaskCanceledException here is the
    // SDK's network timeout, not the caller's cancellation (that one is never aggregated).
    private static bool IsTransientAttempt(Exception attempt) =>
        attempt is TaskCanceledException or IOException or HttpRequestException || IsTransient(attempt);

    // Azure SDK has already retried by the time an exception gets here. A transient one becomes
    // TransientStorageException so the orchestrator's retry policy can try again later.
    // Other errors (e.g. 400 bad entity, 403 no access) stay as they are and are not retried.
    private static async Task WithTransientErrorsMappedAsync(Func<Task> operation)
    {
        try
        {
            await operation();
        }
        catch (Exception ex) when (IsTransient(ex))
        {
            var reason = ex is RequestFailedException failed
                ? $"Table Storage returned {failed.Status}: {failed.ErrorCode}."
                : "Table Storage could not be reached after the SDK's own retries.";
            throw new TransientStorageException(reason, ex);
        }
    }

    private async Task SavePricesCoreAsync(IReadOnlyList<Product> refreshedProducts, CancellationToken cancellationToken)
    {
        var table = await GetTableAsync(ref _pricesTable, PricesTableName, cancellationToken);
        var checkedAt = timeProvider.GetUtcNow();

        // Partition by category, so products of one category can go in one transaction.
        foreach (var group in refreshedProducts.GroupBy(p => p.Category))
        {
            foreach (var chunk in group.Chunk(MaxTransactionSize))
            {
                var actions = chunk.Select(p => new TableTransactionAction(
                    TableTransactionActionType.UpsertReplace,
                    new TableEntity(p.Category, p.Sku)
                    {
                        ["Name"] = p.Name,
                        // Table Storage has no decimal type; a string keeps the exact value.
                        ["Price"] = p.Price.ToString(CultureInfo.InvariantCulture),
                        ["CheckedAt"] = checkedAt,
                    }));

                await table.SubmitTransactionAsync(actions, cancellationToken);
            }
        }
    }

    private async Task SaveSummaryCoreAsync(RefreshSummary summary, CancellationToken cancellationToken)
    {
        var table = await GetTableAsync(ref _summariesTable, SummariesTableName, cancellationToken);

        var entity = new TableEntity(SummaryPartitionKey, summary.InstanceId)
        {
            ["Categories"] = string.Join(",", summary.Categories),
            ["StartedAtUtc"] = DateTime.SpecifyKind(summary.StartedAtUtc, DateTimeKind.Utc),
            ["CompletedAtUtc"] = DateTime.SpecifyKind(summary.CompletedAtUtc, DateTimeKind.Utc),
            ["TotalProducts"] = summary.TotalProducts,
            ["Updated"] = summary.Updated,
            ["Unchanged"] = summary.Unchanged,
            ["Failed"] = summary.Failed,
            ["Batches"] = summary.Batches,
            ["FailedBatches"] = summary.FailedBatches,
        };

        await table.UpsertEntityAsync(entity, TableUpdateMode.Replace, cancellationToken);
    }

    // Creates the table on first use and caches the client. A failed attempt is not cached.
    private Task<TableClient> GetTableAsync(ref Task<TableClient>? cache, string tableName, CancellationToken cancellationToken)
    {
        if (cache is { IsFaulted: false, IsCanceled: false } existing)
        {
            return existing;
        }

        return cache = CreateTableAsync(tableName, cancellationToken);
    }

    private async Task<TableClient> CreateTableAsync(string tableName, CancellationToken cancellationToken)
    {
        var table = serviceClient.GetTableClient(tableName);
        await table.CreateIfNotExistsAsync(cancellationToken);
        return table;
    }
}
