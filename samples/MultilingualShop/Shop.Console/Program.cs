using Shop.Models;
using Shop.Rules;

using var inventory = InventoryModule.Create();
using var checkout = CheckoutModule.Create();

var item = new Product("notebook", OnHand: 8, Reserved: 3, UnitCents: 249);
Console.WriteLine($"{item.Sku} has {inventory.Available(item)} units available");

foreach (var quantity in (long[])[4, 5, 6, 0])
{
    if (checkout.TryQuote(item, quantity, out var quote))
    {
        Console.WriteLine($"{quote.Quantity} x {quote.Sku} at {quote.DiscountPercent}% off = {quote.TotalCents} cents");
    }
    else
    {
        Console.WriteLine($"Cannot order {quantity} x {item.Sku}");
    }
}
