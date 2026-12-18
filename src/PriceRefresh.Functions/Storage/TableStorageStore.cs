using System.Globalization;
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

    public async Task SavePricesAsync(IReadOnlyList<Product> refreshedProducts, CancellationToken cancellationToken)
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

    public async Task SaveSummaryAsync(RefreshSummary summary, CancellationToken cancellationToken)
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
