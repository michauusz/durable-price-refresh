namespace PriceRefresh.Functions.Models;

/// <summary>A catalog product with the price the shop currently uses.</summary>
public sealed record Product(string Sku, string Name, string Category, decimal Price);
