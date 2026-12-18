using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Storage;

/// <summary>Stores the summary of a refresh run. Saving the same run twice must not create duplicates.</summary>
public interface ISummaryStore
{
    Task SaveSummaryAsync(RefreshSummary summary, CancellationToken cancellationToken);
}
