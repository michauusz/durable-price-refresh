namespace PriceRefresh.Functions.Storage;

/// <summary>
/// A storage error that is worth retrying later (timeouts, throttling, 5xx).
/// Azure SDK already retries these a few times within seconds; this exception lets
/// the orchestrator retry again after longer, durable delays.
/// </summary>
public sealed class TransientStorageException(string message, Exception innerException)
    : Exception(message, innerException);
