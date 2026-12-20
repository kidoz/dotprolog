# Call F# and VB.NET from Prolog in a C# shop

A shop has eight notebooks and has already reserved three. Can a customer buy five?
What will they pay? In `samples/MultilingualShop`, a C# application asks Prolog for a
quote. The rules call F# to check stock and VB.NET to calculate the price.

## Run the shop

Run from the [repository root](build-and-test.md) with the .NET 10 runtime installed.
The sample uses the SDK and compiler from this checkout. Its default Modern language
mode enables CLR imports and shared mappings.

```console
dotnet run --project samples/MultilingualShop/Shop.Console
```

Expect these five lines.

```text
notebook has 5 units available
4 x notebook at 0% off = 996 cents
5 x notebook at 10% off = 1121 cents
Cannot order 6 x notebook
Cannot order 0 x notebook
```

Each request uses the same stock snapshot. A quote does not reserve stock.

## Follow one order

1. **Start in C#.** `Shop.Console/Program.cs` creates a `Product` from `Shop.Models`.
   It calls the generated `InventoryModule` to display the available quantity and
   `CheckoutModule` to request each quote. Both factories create disposable facades.
2. **Check stock in F#.** In `Shop.Rules/checkout.pl`, `use_module/2` brings in
   `available/2` from `inventory.pl`. Its `available_units/2` goal invokes
   `Shop.Inventory/Stock.fs`. The F# function subtracts reserved stock and clamps the
   result to zero. The compiled method name `AvailableUnits` matches `inventory.dpli`.
3. **Choose the discount in Prolog.** The checkout rule accepts positive quantities
   up to the available count. At five units it selects 10% off. For six or zero,
   the rule fails before pricing and the generated `TryQuote` returns `false`.
4. **Calculate the price in VB.NET.** `Shop.Discounts/Pricing.vb` multiplies five by
   249 cents and applies the discount. It rounds the final 1120.5 cents to 1121,
   with ties away from zero. The VB project sets `Shop.Discounts` as its root namespace,
   so the public module's full name is `Shop.Discounts.Pricing`.
5. **Read the typed result in C#.** VB.NET returns a `Shop.Models.Quote` to Prolog.
   The generated facade converts the resulting term back into a C# `Quote` for the
   caller. On a rejected request the console ignores the output parameter.

## Inspect the bindings

Open `Shop.Rules/Shop.Rules.dplproj`. Ordinary project references bring the two
providers and the C# models into the build. The provider projects reference only
`Shop.Models`. Neither needs a handwritten adapter or a DotProlog dependency.

The editor examples use [the extension built from this checkout](https://github.com/kidoz/dotprolog/blob/main/src/DotProlog.VSCode/README.md#build-and-test).
After building the shop, select `Shop.Rules.dplproj` in a trusted VS Code workspace.
Use **Go to Implementation** on `available_units` in `inventory.pl` to open
`Shop.Inventory/Stock.fs`. Repeat on `calculate_price` in `checkout.pl` to open
`Shop.Discounts/Pricing.vb`. **F12** still opens the matching contract.
To explore the available overloads without changing the sample, run
**DotProlog: Import CLR Method**, choose **Insert into contract**, search
for `Pricing.Calculate` and cancel before inserting.

Navigation needs local source files that match the provider builds and their debug symbols.
If the project moved or navigation stops finding a method, rebuild from the repository root.

```sh
dotnet build samples/MultilingualShop/Shop.Rules/Shop.Rules.dplproj --no-incremental
```

Both contracts use the [shared mappings](../dotnet-integration.md#share-record-mappings-across-modules)
in `Shop.Rules/models.dplmap`. The product in the console becomes
`product(notebook, 8, 3, 249)`. The order of the fields matches the C# constructor.

In VS Code, select `Shop.Rules.dplproj` and open `models.dplmap`. With CodeLens
enabled, click **record(product) · 4 references** to see how the two contracts
use the same mapping. Each has one import and one export that takes a product.
Click **record(quote) · 2 references** to find both uses in `checkout.dpli`.
The import's last argument represents the VB return value.

In `inventory.dpli`, place the cursor after `pro` in `record(product)` and
press **Ctrl+Space**. The `product` suggestion shows **4 references** and
**0 constructor uses**. The four references come from the contracts. Both
Prolog modules currently pass a variable instead of constructing a product.

Open the details for the highlighted suggestion before accepting it. The
preview shows the declaration location and the field order for `product/4`.

```text
Shared record product → Shop.Models.Product
product/4 · models.dplmap:1
  Sku  atom → string
  OnHand  int32 → int
  Reserved  int32 → int
  UnitCents  int32 → int
```

Accepting the suggestion inserts only `product`. In `checkout.dpli`, the
same mapping supplies the first argument of the VB.NET pricing method.

```prolog
:- clr_import('Shop.Discounts.Pricing', 'Calculate', calculate_price/4,
              [in(record(product)), in(integer), in(int32), out(record(quote))]).
:- clr_export(quote/3, semidet,
              [in(item, record(product)), in(quantity, integer), out(result, record(quote))]).
```

Here `integer` maps to VB `Long` and C# `long`. The percentage uses `int32` for
VB `Integer`. The `semidet` export generates the following method in
`Shop.Rules/obj/prolog/CheckoutModule.g.cs`.

```csharp
bool TryQuote(Product item, long quantity, out Quote result);
```

In `checkout.dpli`, click **calculate_price/4 · 1 Prolog call** above the import to find
the call to the VB method in `checkout.pl`. The export shows **quote/3 · 0 Prolog calls**.
The C# console calls `TryQuote` through the generated facade, so that call
falls outside the Prolog count.

### Compare the same binding across editor features

In `checkout.pl`, place the cursor after `calcu` in `calculate_price` and
press **Ctrl+Space**. Open the suggestion details before accepting it.

| Where to look | What to check |
|---|---|
| Completion for `calculate_price/4` | The VB.NET signature and **1 Prolog call** appear above the `Product` input and `Quote` result layouts. |
| Completion at the start of `Item` | Both `Item` and `product/4` preview the four product fields. Only the constructor shows **0 constructor uses**. |
| Completion at the start of `Quote` | `Quote`, `Result` and `_` preview the returned record. Keep `Quote` to pass it back to C#. |
| Signature help inside the call | The first argument shows `Product`. The fourth shows `Quote`, ending with `TotalCents  integer → long`. |
| Hover over `calculate_price` | Both layouts appear in the same order as in completion. The last line counts Prolog calls. |
| Hover over the exported `quote` | The generated C# `TryQuote` signature uses the same layouts and has **0 Prolog calls**. |

For the F# method, request completion on `available_units` in `inventory.pl`.
Its input has the same `Product` layout. The result is a scalar `long`.

Append `probe(Item) :- calculate_price(Item, 2, 0, _).`
to `inventory.pl` without saving. Request completion again in `checkout.pl`
to see **2 Prolog calls**. Place the cursor inside the argument list of
`calculate_price` and run **Trigger Parameter Hints** from the Command Palette.
The same count appears below the VB.NET signature. Undo the edit in
`inventory.pl` and request the hints again to see **1 Prolog call**.

Temporarily append `probe :- quote(_, 1, _).` to `checkout.pl`. Hover over
`quote` in the clause head or its export in `checkout.dpli` to see
**1 Prolog call** before saving, even with CodeLens off. Undo the edit.

## Check the CLR calls before running

Starting at the repository root, lint both contracts together with the shared mappings.

```console
cd samples/MultilingualShop/Shop.Rules
dotnet run --project ../../../src/DotProlog.Tool -- lint --warnings-as-errors --mapping models.dplmap --contract inventory.dpli --contract checkout.dpli inventory.pl checkout.pl
cd ../../..
```

The sample passes. To see the check, temporarily replace `Percent` in the
`calculate_price/4` call with `2147483648`. Lint reports `DPL3056` at that number
because it exceeds the range of VB `Integer`. It also reports `DPL3001` because
`Percent` now appears only once. Restore `Percent` to clear both warnings.

In VS Code, select `Shop.Rules.dplproj` and try **Ctrl+Space** after
`calculate_price(` in `checkout.pl`. The first input accepts `Item` or the
`product/4` constructor. In the unchanged sample, the suggestion shows
`Shop.Models.Product · 0 constructor uses`. Highlight `product/4` and open
its details to see the same layout as in `inventory.dpli`. The preview shows
that `OnHand` comes before `Reserved`, even though both map to a CLR `int`.
Accept the constructor to insert four editable fields. Press **Tab** to move from
`Sku` to `OnHand`. Signature help highlights `OnHand: int32` and identifies
`Shop.Models.Product.OnHand` as a CLR `int`. It also shows how many times the
property is used in parsed clauses, including unsaved edits in `inventory.pl`.
The new call counts once its clause parses. Move past the closing parenthesis
to see the `calculate_price/4` arguments again. Undo the edit and try the
second argument to see `Quantity`. The final argument offers `Quote` to
receive the VB.NET method's return value.

### Trace a constructor across modules

To inspect a record, temporarily replace `Item` in the
`calculate_price/4` call with `product(notebook, 8, 3, 249)`. When the clause
is complete, VS Code can display `Sku:`, `OnHand:`, `Reserved:` and `UnitCents:`
beside the four arguments. Place the cursor on `8` and run **Trigger Parameter
Hints**. The signature shows **1 constructor use** below `Shop.Models.Product`
and **1 reference** for the active property, `OnHand`. Hover over `8` to see
`Shop.Models.Product.OnHand · int32 → int` and **1 reference**.
Before saving, try **Ctrl+Space** at the start of `Item` in the
`available_units(Item, Units)` call in `inventory.pl`. The `product/4`
suggestion now shows **1 constructor use**. Repeat completion inside
`record(product)` in `inventory.dpli` to see **4 references** and **1 constructor use**.

Return to `checkout.pl` and press **F12** on `8` to select `'OnHand'` in
`models.dplmap`. Navigation also works with inlay hints off. If hints are on,
hover over the `OnHand:` label to see
the same types and count. The label also links to the property.
Click **OnHand · 1 reference** above the
field or press **Shift+F12** and open the `checkout.pl` result. VS Code
selects `8` in the constructor, even before you save the edit.

Hover over `product`. The popup shows `Shop.Models.Product` and
the four properties in argument order. The last property, `UnitCents  int32 → int`,
shows how the fourth argument reaches the CLR. The **4 references** below the
layout count the uses of `record(product)` in the two contracts. The next line
shows **1 constructor use** for the term you just entered. You can see both
counts with CodeLens turned off. Press **F12** on `product`.
VS Code opens `models.dplmap` and selects the mapping name in `clr_record/4`.
Hover over the second `product` on that line, just after `'Shop.Models.Product'`.
This is the Prolog functor. Its popup shows the same field layout and both counts.
Click **product/4 · 1 constructor use** above the declaration or press
**Shift+F12** on the third argument of `clr_record/4`. Open the result to
select `product` in `checkout.pl`.

Leave that edit in place. In `inventory.pl`, temporarily replace `Item` in
`available_units(Item, Units)` with `product(notebook, 12, 3, 249)`. Press
**Shift+F12** on `product` in this call. The results include both the F# call
in `inventory.pl` and the VB.NET call in `checkout.pl` because both use the same
mapping.

Hover over `12` in `inventory.pl` to see **2 references** before saving.
The `OnHand:` label beside `8` in `checkout.pl` now shows the same count
even though you edited only `inventory.pl`.
Press **Shift+F12** on `12`. The results select `12` in
`inventory.pl` and `8` in `checkout.pl`. Both values supply `Product.OnHand`.
Undo both edits. The constructor count returns to zero and the mapping
still has four references.

To check an F# call, temporarily change `available_units(Item, Units)` in
`inventory.pl` to `available_units(Item)`. The F# function takes one parameter,
but the Prolog call needs two arguments. Warning `DPL3057` suggests
`available_units(in(record(product)), out(integer))`. The unused `Units` in the
head also triggers `DPL3001`. In VS Code, open **Quick Fix**
on `available_units` and choose **Capture CLR result in Result**. The call becomes
`available_units(Item, Result)`. The fix preserves the existing `Units` in the
head. To return the count, change the head to `available(Item, Result)` too.
Both singleton warnings clear. Restore `Units` in both places to match the sample.

The other action, **Add missing CLR result argument (_)**, discards the result.
The checkout rule needs the stock count, so keep a named variable here.

## Change the policy

In `Shop.Rules/checkout.pl`, change `Quantity >= 5` to `Quantity >= 4`. Rerun the
console. The four-unit quote now costs 896 cents, and the five-unit quote stays
at 1121 cents. Restore the threshold to five before running the integration test.

## Publish a native executable

Install the [NativeAOT prerequisites](publish-nativeaot.md) for your host.
For example, on an Apple Silicon Mac run the following commands.

```console
dotnet publish samples/MultilingualShop/Shop.Console -c Release -r osx-arm64 -o artifacts/shop
./artifacts/shop/Shop.Console
```

Use the matching runtime identifier on other hosts, such as `linux-x64` or
`win-x64`. On Windows run `artifacts\shop\Shop.Console.exe`. The console project
enables NativeAOT. The executable should print the same five lines.
