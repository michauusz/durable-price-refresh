using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Tests.Models;

public class RefreshSummaryTests
{
    [Fact]
    public void Adds_up_batch_results()
    {
        var started = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
        BatchResult[] results =
        [
            BatchResult.Succeeded(1, productCount: 20, updated: 12),
            BatchResult.FailedBatch(2, productCount: 20, error: "429"),
            BatchResult.Succeeded(3, productCount: 5, updated: 5),
        ];

        var summary = RefreshSummary.Create("id-1", ["books"], started, started.AddSeconds(30), results);

        summary.Should().BeEquivalentTo(new
        {
            InstanceId = "id-1",
            TotalProducts = 45,
            Updated = 17,
            Unchanged = 8,
            Failed = 20,
            Batches = 3,
            FailedBatches = 1,
        });
    }

    [Fact]
    public void A_failed_batch_counts_neither_as_updated_nor_unchanged()
    {
        var batch = BatchResult.FailedBatch(1, productCount: 20, error: "503");

        batch.Should().BeEquivalentTo(new { Updated = 0, Unchanged = 0, Failed = true, Error = "503" });
    }
}
