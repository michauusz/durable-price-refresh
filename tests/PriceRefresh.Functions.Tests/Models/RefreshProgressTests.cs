using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Tests.Models;

public class RefreshProgressTests
{
    [Fact]
    public void Starts_with_nothing_processed()
    {
        RefreshProgress.Start(300).Should().Be(new RefreshProgress(Total: 300, Processed: 0, Failed: 0));
    }

    [Fact]
    public void A_successful_batch_adds_to_processed_only()
    {
        var progress = RefreshProgress.Start(100).Add(BatchResult.Succeeded(1, productCount: 20, updated: 7));

        progress.Should().Be(new RefreshProgress(Total: 100, Processed: 20, Failed: 0));
    }

    [Fact]
    public void A_failed_batch_adds_to_processed_and_failed()
    {
        var progress = RefreshProgress.Start(100)
            .Add(BatchResult.Succeeded(1, productCount: 20, updated: 7))
            .Add(BatchResult.FailedBatch(2, productCount: 20, error: "503"));

        progress.Should().Be(new RefreshProgress(Total: 100, Processed: 40, Failed: 20));
    }
}
