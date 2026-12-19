namespace Shop.Models;

/// <summary>The price of one order after applying the quantity discount.</summary>
public sealed record Quote(string Sku, long Quantity, int DiscountPercent, long TotalCents);
