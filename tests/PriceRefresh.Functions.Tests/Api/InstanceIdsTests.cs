using PriceRefresh.Functions.Api;

namespace PriceRefresh.Functions.Tests.Api;

public class InstanceIdsTests
{
    [Theory]
    [InlineData("demo-1")]
    [InlineData("A_b-9")]
    [InlineData("x")]
    public void Maps_a_valid_request_id_to_a_prefixed_instance_id(string requestId)
    {
        InstanceIds.TryFromRequestId(requestId, out var instanceId).Should().BeTrue();

        instanceId.Should().Be("price-refresh-" + requestId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("trailing-line-break\n")]
    [InlineData("slash/inside")]
    [InlineData("hash#")]
    [InlineData("zażółć")]
    public void Rejects_ids_that_are_not_safe_in_urls_and_storage_keys(string requestId)
    {
        InstanceIds.TryFromRequestId(requestId, out _).Should().BeFalse();
    }

    [Fact]
    public void Accepts_64_characters_and_rejects_65()
    {
        InstanceIds.TryFromRequestId(new string('a', 64), out _).Should().BeTrue();
        InstanceIds.TryFromRequestId(new string('a', 65), out _).Should().BeFalse();
    }
}
