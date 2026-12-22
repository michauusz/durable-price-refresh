using PriceRefresh.Functions.Orchestration;

namespace PriceRefresh.Functions.Tests.Orchestration;

public class BatchPlannerTests
{
    [Fact]
    public void Splits_products_into_numbered_batches_and_keeps_the_order()
    {
        var products = TestData.Products(45);

        var batches = BatchPlanner.CreateBatches(products, batchSize: 20);

        batches.Select(b => b.BatchNumber).Should().Equal(1, 2, 3);
        batches.Select(b => b.Products.Count).Should().Equal(20, 20, 5);
        batches.SelectMany(b => b.Products).Should().Equal(products);
    }

    [Fact]
    public void Creates_full_batches_when_the_count_divides_evenly()
    {
        var batches = BatchPlanner.CreateBatches(TestData.Products(40), batchSize: 20);

        batches.Should().HaveCount(2).And.OnlyContain(b => b.Products.Count == 20);
    }

    [Fact]
    public void Returns_no_batches_for_no_products()
    {
        BatchPlanner.CreateBatches([], batchSize: 20).Should().BeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Rejects_a_batch_size_below_one(int batchSize)
    {
        var act = () => BatchPlanner.CreateBatches(TestData.Products(3), batchSize);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
