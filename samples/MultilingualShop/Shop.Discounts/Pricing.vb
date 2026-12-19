Imports Shop.Models

Public Module Pricing
    Public Function Calculate(item As Product, quantity As Long, percent As Integer) As Quote
        ArgumentNullException.ThrowIfNull(item)
        Dim subtotal As Decimal = CDec(item.UnitCents) * quantity
        Dim total As Decimal = subtotal * (100 - percent) / 100D
        Return New Quote(item.Sku, quantity, percent, CLng(Math.Round(total, MidpointRounding.AwayFromZero)))
    End Function
End Module
