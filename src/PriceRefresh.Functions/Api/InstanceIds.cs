using System.Text.RegularExpressions;

namespace PriceRefresh.Functions.Api;

/// <summary>Builds orchestration instance ids from client request ids.</summary>
public static partial class InstanceIds
{
    public const string Prefix = "price-refresh-";

    /// <summary>
    /// Turns a request id into an instance id, so the same request id always maps to the same
    /// orchestration. Only letters, digits, '-' and '_' are allowed (1–64 characters), which keeps
    /// the id safe in URLs and in the storage keys Durable Functions uses.
    /// </summary>
    public static bool TryFromRequestId(string requestId, out string instanceId)
    {
        if (RequestIdPattern().IsMatch(requestId))
        {
            instanceId = Prefix + requestId;
            return true;
        }

        instanceId = string.Empty;
        return false;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex RequestIdPattern();
}
