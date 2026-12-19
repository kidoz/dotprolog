namespace Shop.Inventory

open Shop.Models

module Stock =
    [<CompiledName("AvailableUnits")>]
    let availableUnits (item: Product) =
        max 0L (int64 item.OnHand - int64 item.Reserved)
