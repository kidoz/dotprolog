namespace Shop.Models;

/// <summary>A stock snapshot with a price per unit in cents.</summary>
public sealed record Product(string Sku, int OnHand, int Reserved, int UnitCents);
