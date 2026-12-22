using PriceRefresh.Functions.Models;

namespace PriceRefresh.Functions.Tests;

internal static class TestData
{
    public static IReadOnlyList<Product> Products(int count, string category = "books") =>
        Enumerable.Range(1, count)
            .Select(i => new Product($"SKU-{i:D5}", $"Product {i}", category, Price: 10m + i))
            .ToList();
}
