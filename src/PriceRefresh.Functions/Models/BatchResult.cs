namespace PriceRefresh.Functions.Models;

/// <summary>Outcome of one batch. A failed batch counts all its products as failed.</summary>
public sealed record BatchResult(int BatchNumber, int ProductCount, int Updated, int Unchanged, bool Failed, string? Error)
{
    public static BatchResult Succeeded(int batchNumber, int productCount, int updated) =>
        new(batchNumber, productCount, updated, productCount - updated, Failed: false, Error: null);

    public static BatchResult FailedBatch(int batchNumber, int productCount, string error) =>
        new(batchNumber, productCount, Updated: 0, Unchanged: 0, Failed: true, error);
}
