# .NET integration reference {#net-integration}

DotProlog offers an embedded engine and generated typed facades over `.dplproj` libraries. This
page describes their contracts. For complete procedures, see [embed Prolog in C#](how-to/embed-engine.md),
[create a typed library](how-to/create-library.md), and [reference a Prolog project](how-to/reference-project.md).

## Embed the engine

`ConsultText` returns load diagnostics and a success flag. Check it before querying.
`Query(...).Solutions()` lazily enumerates named bindings. A minimal successful query is:

```csharp
using DotProlog.Compiler;
using DotProlog.Runtime;

using var engine = new PrologEngine(PrologLanguageMode.StrictIso);
var loaded = engine.ConsultText("colour(red). colour(green). colour(blue).\n");

if (!loaded.Success)
{
    foreach (var diagnostic in loaded.Diagnostics)
        Console.Error.WriteLine(diagnostic);
    return;
}

foreach (PrologSolution solution in engine.Query("colour(C)").Solutions())
{
    Console.WriteLine(solution["C"]);
}

bool trueStatement = engine.Query("1 < 2").Prove();
```

Keep the final `\n` in the C# string. In StrictIso, the final clause terminator
needs [following layout](reference/iso-processor-characteristics.md#text-and-syntax).
This matters for source strings that lack a file's usual trailing newline.

Each binding is marshalled into a `PrologValue` before the engine backtracks. Saved answers
remain valid after the query advances or the engine is disposed. Solutions are lazy, so callers
may stop enumerating an unbounded goal.

Use `solution["C"]` or `solution.TryGetValue("C", out var value)` to read a named binding.
Names are case-sensitive. `solution.Bindings` enumerates the variables in first-occurrence
order, omitting anonymous `_` variables. Treat `Bindings` and `query.VariableNames` as
read-only views. The concrete collection types can change.

One engine runs one goal at a time and is not thread-safe. Use separate engine instances when
independent callers need to execute concurrently. Once a `PrologQuery.Solutions()` or
`PrologHost.CallAll()` enumeration starts, it owns the machine until exhaustion or disposal.
Another call on that engine throws `InvalidOperationException` before changing the active call;
the original enumeration can continue. This also applies to generated streaming facade methods.
Materialize results with `ToList()` before making calls inside a loop, or use a separate engine.
An enumerator that is dropped without `Dispose` gives the call up when it is collected, so one
that is forgotten does not keep the engine unusable for good; disposing it releases the engine at
once. Either way the cancellation token a call installed is put back before the engine is given
up, so a call that starts next keeps its own token.

`ConsultFile` and `ConsultText` return load diagnostics and a success flag. A path the process
cannot load is a `PrologException` carrying `existence_error(source_sink, Path)`,
`permission_error(open, source_sink, Culprit)`, or `system_error`, rather than an I/O exception.
After a consult, `engine.SourcesRead` lists every file the sources read, including the targets of
`include/1`; use it to decide when a loaded program must be loaded again.

The parameterless constructor selects `PrologLanguageMode.Modern`, where double-quoted text reads
as a list of characters. Pass `PrologLanguageMode.StrictIso` before consulting any source to
restrict predefined features to the ISO Parts 1–3 inventory, or pass a `PrologFlagOverrides` to
seed another initial `double_quotes` value. The selection is immutable for the lifetime of the
engine.

## Bind a predicate

`PrologHost.Bind` resolves a loaded predicate once. Append this code to the previous
example. It loads a plain rule in the same StrictIso engine before binding it.

```csharp
var rules = engine.ConsultText("discount(P, Rate, R) :- R is P * (100 - Rate) / 100.\n");
if (!rules.Success)
{
    foreach (var diagnostic in rules.Diagnostics)
        Console.Error.WriteLine(diagnostic);
    return;
}

var host = new PrologHost(engine.Machine);
PrologPredicate discount = host.Bind("discount", 3);

PrologValue[]? result = host.CallOnce(
    discount,
    PrologInput.Float(100.0),
    PrologInput.Integer(10),
    PrologInput.Output);
Console.WriteLine(result?[0]);  // 90
```

| Method | Result |
|---|---|
| `Prove` | Success/failure, ignoring outputs |
| `CallOnce` | First solution's output values, or `null` on failure; later solutions are discarded |
| `CallAll` | Lazy sequence of output-value arrays, one per solution |

These methods do not validate a determinism declaration. Generated facades select the call shape
from the `.dpli` contract. Streaming facade methods and the token-aware `CallAll` overload observe
cooperative cancellation before the first solution and while resuming for later solutions. Disposing
an enumerator before exhaustion discards the remaining call state and permits immediate engine reuse.
Cancellation cannot interrupt arbitrary blocking foreign code.

## Define a `.dplproj` library

A library contains portable Prolog source and a `.dpli` contract that describes its .NET surface.
This example uses Modern mode for the `module/2` declaration. Save it as `pricing.pl`.

```prolog
:- module(pricing, [discount/3, in_catalogue/1]).

discount(Price, Percent, Result) :-
    Result is Price * (100 - Percent) / 100.

in_catalogue(widget).
in_catalogue(gadget).
```

Save the matching contract as `pricing.dpli`. It assigns CLR types, argument modes and determinism.

```prolog
:- clr_module('Pricing').
:- clr_namespace('PricingRules').
:- clr_export(
    discount/3,
    det,
    [in(price, float), in(percent, integer), out(result, float)]
).
:- clr_export(in_catalogue/1, semidet, [in(item, atom)]).
```

The SDK generates an interface and implementation during the build:

```csharp
using PricingRules;

using IPricingModule pricing = PricingModule.Create();

double result = pricing.Discount(100.0, 15);
bool found = pricing.InCatalogue("widget");
```

## Pass records through a typed facade

In a Modern project, a `clr_export` can accept and return a class from a referenced
library. For example, suppose the rules project references a library containing
this C# record.

```csharp
namespace Business;
public sealed record Product(string Name, int Units);
```

Define the rule in `stock.pl`.

```prolog
replenish(product(Name, Before), product(Name, After)) :-
    After is Before + 3.
```

In `stock.dpli`, declare the mapping once with `clr_record/4`. Its arguments
are the local name, the full CLR name, the Prolog functor and the ordered fields.
Use `record(Name)` for both input and output.

```prolog
:- clr_module('Stock').
:- clr_record(product, 'Business.Product', product,
              [field('Name', atom), field('Units', int32)]).
:- clr_export(replenish/2, det, [in(item, record(product)), out(updated, record(product))]).
```

Reference the rules project and import its generated namespace in the caller.
The generated method takes and returns a `Business.Product`. Each example produces
a product named `apple` with seven units.

```csharp
using var rules = StockModule.Create();
Business.Product result = rules.Replenish(new Business.Product("apple", 4));
```

```fsharp
let replenish () : Business.Product =
    use rules = StockModule.Create()
    rules.Replenish(Business.Product("apple", 4))
```

```vbnet
Using rules = StockModule.Create()
    Dim result As Business.Product = rules.Replenish(New Business.Product("apple", 4))
End Using
```

The class can also be an F# record or a Visual Basic class. Use the exact CLR
namespace and property names. The [packed SDK test](https://github.com/kidoz/dotprolog/blob/main/tests/Integration/ForeignPredicateTests.cs)
exports the same predicate three times with different input classes, giving all
three callers a strongly typed overload.

- The facade reads each input property once. An input-only class can have a private
  constructor. Null input records and null reference fields raise `ArgumentNullException`.
- For outputs, the facade checks the functor and arity, converts each field and
  calls a public constructor in field order. Incompatible terms and fields raise
  `PrologException`. Exceptions from getters and constructors reach the caller.
- The [record mapping rules](#map-a-compound-term-to-a-record-or-class) for property
  names, field types and nesting apply in both directions. Use `list(record(...))`
  for a read-only list of objects. A record field may itself hold a record or array.
  The combined limit is eight layers. Each `int32` field must fit a signed 32-bit
  integer and a `boolean` field must be the atom `true` or `false`.
- Existing return conventions apply. A `semidet` method uses `Try...` and an output
  parameter. A `multi` or `nondet` method streams typed results. Multiple outputs
  become members of the generated result type.
- The SDK verifies record types against the project references at build time.
  An incompatible constructor or property produces `DPL4008` at the mapping
  even if the contract has no imports.

### Share a mapping between imports and exports

A Modern `.dpli` file can use the same mapping for a .NET method and a Prolog
rule. For example, with the [F# stock library](#map-a-compound-term-to-a-record-or-class)
referenced, this contract shares one product layout across four argument positions.

```prolog
:- clr_module('Rules').
:- clr_record(fs_product, 'Shop.FSharp.Product', product,
              [field('Name', atom), field('Units', int32)]).
:- clr_import('Shop.FSharp.Stock', 'Restock', restock/2,
              [in(record(fs_product)), out(record(fs_product))]).
:- clr_export(replenish/2, det,
              [in(item, record(fs_product)), out(updated, record(fs_product))]).
```

The corresponding rule can call the imported predicate directly.

```prolog
replenish(Item, Updated) :- restock(Item, Updated).
```

Here `fs_product` names the mapping and `product` names the Prolog functor.
A separate `vb_product` mapping can represent the same `product/2` term using
a different class. Names are case-sensitive identifier atoms. Declarations in
a `.dpli` file are local to that contract and can appear before or after their uses.

You can also use named records inside other records and collections. For example,
if `Business.Cart.Items` is a `Business.Product[]`, add this declaration to
`stock.dpli` alongside the `product` mapping.

```prolog
:- clr_record(cart, 'Business.Cart', cart, [field('Items', array(record(product)))]).
```

This maps `cart([product(apple, 4)])` to a cart containing one product. The
eight-layer nesting limit includes the contents of referenced mappings.
Cycles are invalid. To bound generated code size, named references in one contract
can expand to a combined 1,048,576 characters of CLR type descriptors.

### Share record mappings across modules

In a Modern `.dplproj`, move layouts used by several modules into a `.dplmap`
file. The SDK includes `**/*.dplmap` by default. These files contain only
`clr_record/4` directives and need no matching `.pl` file. Each module keeps
its own paired `.pl` and `.dpli` files.

For example, put the following declaration in `models/product.dplmap` and
remove the local declaration from `stock.dpli`.

```prolog
:- clr_record(product, 'Business.Product', product,
              [field('Name', atom), field('Units', int32)]).
```

The two contracts can now refer to the same `Business.Product` layout.
In `stock.dpli`, keep the export for the `replenish/2` rule above.

```prolog
:- clr_module('Stock').
:- clr_export(replenish/2, det, [in(item, record(product)), out(updated, record(product))]).
```

In `inventory.dpli`, export a second predicate.

```prolog
:- clr_module('Inventory').
:- clr_export(stock_item/1, det, [out(item, record(product))]).
```

Its source in `inventory.pl` can be a single fact.

```prolog
stock_item(product(pear, 5)).
```

Shared declarations can refer to each other in any file order. A private layout
in a contract may use a shared layout. Every shared name must be unique and
shared declarations can only depend on other shared declarations. Remove any
local declaration with the same name when moving a layout into the shared set.

For files outside the project directory, or when `EnableDefaultPrologItems` is
`false`, add a `PrologMapping` item explicitly. Include each file only once.

```xml
<ItemGroup>
  <PrologMapping Include="../Shared/product.dplmap" />
</ItemGroup>
```

The SDK tracks additions, edits, renames and deletions as build inputs. Lint
takes the files explicitly. [Install the CLI](index.md#run-a-single-file) and repeat `--mapping` for each file.

```console
dotnet prolog lint --mapping models/product.dplmap
dotnet prolog lint --mapping models/product.dplmap --contract stock.dpli --contract inventory.dpli stock.pl inventory.pl
```

The first command validates the shared declarations alone. The second checks
both contracts with those declarations. Build the project to verify the CLR
properties and constructors at each import or export.

## Call a static .NET method from Prolog

[Run the multilingual shop](how-to/multilingual-shop.md) to see a C# console use both
F# and VB.NET providers through two Prolog modules.

In a Modern `.dplproj`, add a reference to the library that supplies the method.
The library can be written in C#, F# or Visual Basic. It needs no DotProlog dependency.

```xml
<ItemGroup>
  <ProjectReference Include="../Business/Business.csproj" />
</ItemGroup>
```

For example, the referenced C# library could define this method.

```csharp
namespace Business;

public static class Pricing
{
    public static double Discount(double price, int percent) =>
        price * (100 - percent) / 100;
}
```

Declare the binding in `pricing.dpli` alongside the rule's export.

```prolog
:- clr_module('Rules').
:- clr_import('Business.Pricing', 'Discount', discount/3,
              [in(float), in(int32), out(float)]).
:- clr_export(final_price/3, det,
              [in(price, float), in(percent, integer), out(result, float)]).
```

Use the imported predicate in `pricing.pl`. The query `final_price(100.0, 15, X)`
now binds `X` to `85.0` once.

```prolog
final_price(Price, Percent, Amount) :- discount(Price, Percent, Amount).
```

### Generate an import from a selected method

This walkthrough uses [the VS Code extension built from source](https://github.com/kidoz/dotprolog/blob/main/src/DotProlog.VSCode/README.md#build-and-test).
Build the Modern project once, select it in a trusted VS Code workspace and run
**DotProlog: Import CLR Method** from a Prolog source or its contract.
Choose **Insert into contract** for an editable `clr_import/4` or **Generate on build**
for a project item. Search for `Pricing.Discount`, choose the exact overload and
review the proposed edit. Save it and build to verify the binding.

You can also write the item directly. Keep the provider reference and replace
just the `clr_import/4` above with this selection in the `.dplproj`. Keep the
module and export in the contract.

```xml
<ItemGroup>
  <PrologClrImport Include="Business.Pricing.Discount(System.Double,System.Int32)"
                   Assembly="Business" ReturnType="System.Double" Predicate="discount" />
</ItemGroup>
```

Use the assembly's simple name and the exact compiled signature, including
`()` for zero arguments. The SDK generates only explicitly selected imports
and handwritten declarations. It writes generated files under the intermediate
directory and leaves contracts untouched. A clean command-line build works
without an editor or a previous build. A changed overload or assembly that
no longer matches the selection fails the build.

If a mapping has several possible meanings, specify `Types` for every parameter
in order and the result last. For example, a method taking and returning
`System.String` can use `Types="atom,string"`. Spell a vector as `System.String[]`
and a read-only list as `System.Collections.Generic.IReadOnlyList[System.String]`.
A project selection can use `record(Name)` from a shared `.dplmap`. A mapping
local to a contract is available when inserting into that contract.

### Select the CLR signature

The first two atoms in `clr_import/4` give the exact, case-sensitive CLR type and method names. Include
the Visual Basic root namespace or the compiled F# name where applicable. Use a public
top-level class or struct and a public static synchronous method. The method and type
must be non-generic. Arguments must be passed by value, with no optional or parameter-array
arguments. Each `in(Type)` selects one parameter in order. The single final `out(Type)`
selects the return value. The predicate arity includes that result.

| Import type | CLR type | Required Prolog value |
|---|---|---|
| `sbyte`, `byte` | `System.SByte`, `System.Byte` | Integer from −128 to 127 or 0 to 255, respectively |
| `int16`, `uint16` | `System.Int16`, `System.UInt16` | Signed or unsigned 16-bit integer |
| `int32` | `System.Int32` | Signed 32-bit integer |
| `uint32`, `uint64` | `System.UInt32`, `System.UInt64` | Unsigned 32-bit or 64-bit integer |
| `single` | `System.Single` | Finite float rounded to binary32 |
| `decimal` | `System.Decimal` | Exact compound such as `decimal(1230, 2)` |
| `guid` | `System.Guid` | Lowercase atom such as `'12345678-1234-1234-1234-123456789abc'` |
| `date_only` | `System.DateOnly` | Atom such as `'2026-12-20'` |
| `time_only` | `System.TimeOnly` | Atom such as `'14:30:00.0000000'` |
| `date_time_offset` | `System.DateTimeOffset` | Atom such as `'2026-12-20T14:30:00.0000000+03:00'` |
| `time_span` | `System.TimeSpan` | Constant-format atom such as `'1.02:03:04'` |
| `integer` | `System.Int64` | Signed 64-bit integer |
| `float` | `System.Double` | Finite float, such as `100.0` |
| `boolean` | `System.Boolean` | Atom `true` or `false` |
| `atom` | `System.String` | Atom, such as `apple` |
| `string` | `System.String` | Modern string term |
| `list(T)` | `IReadOnlyList<T>` | Proper list of values of type `T` |
| `array(T)` | `T[]` | Proper list of values of type `T` |
| `record(Type, Functor, Fields)` | Inline class mapping | Compound term with one argument per field |
| `record(Name)` | Class declared by `clr_record/4` | Same term as the referenced mapping |

The new numeric, GUID and time mappings also work in Modern typed exports,
record fields and collection elements. Integer inputs must fit the declared
range. `uint64` accepts values through `18446744073709551615`. Overflow when
rounding to `single` raises `evaluation_error(float_overflow)`.

Use `decimal(Coefficient, Scale)` for `Coefficient / 10^Scale`. For example,
`decimal(1230, 2)` represents 12.30 and preserves both fractional places.
The coefficient is a signed integer with magnitude at most 2⁹⁶ − 1. Scale
is an integer from 0 to 28. Out-of-range fields raise `representation_error(decimal)`
or `representation_error(decimal_scale)`. A float in place of the compound
raises `type_error(compound, X)`. Signed zero becomes zero with the same scale.

Date and time atoms use invariant round-trip formatting with seven fractional
digits for times and an explicit offset for `date_time_offset`. Durations use
the invariant .NET `c` format. A noncanonical atom raises a domain error.
The linter reports known incompatible literals as `DPL3056`.

The declaration determines the Prolog text kind in both directions. Use
`atom_string(apple, S)` to construct a string regardless of the `double_quotes`
flag. Modern exports also accept `string` and `list(string)`. Use `array(T)` for imports or
inside a record field. A top-level collection export uses `list(T)`.

For example, reference `FsProvider.fsproj` and `VbProvider.vbproj` in the same
way as the C# project above. Suppose the F# module exposes a compiled method
`Prefix(string, string[])` returning `string[]` and the Visual Basic module
exposes `Reverse(IReadOnlyList(Of String))` returning the same list interface.
Their declarations can share a contract.

```prolog
:- clr_module('Rules').
:- clr_import('Shop.FSharp.Labels', 'Prefix', prefix_labels/3,
              [in(string), in(array(atom)), out(array(string))]).
:- clr_import('Shop.VisualBasic.Labels', 'Reverse', reverse_labels/2,
              [in(list(string)), out(list(string))]).
:- clr_export(decorate/3, det,
              [in(label, string), in(items, list(atom)), out(result, list(string))]).
```

The Prolog rule passes the F# result directly to Visual Basic.

```prolog
decorate(Label, Items, Result) :-
    prefix_labels(Label, Items, Text),
    reverse_labels(Text, Result).
```

From C#, `rules.Decorate("★", new[] { "apple", "梨" })` returns the strings
`★梨` and `★apple`, in that order. The [packed SDK test](https://github.com/kidoz/dotprolog/blob/main/tests/Integration/ForeignPredicateTests.cs)
includes both provider implementations and the C# caller.

Collection types select exact overloads. For example, `list(array(int32))`
selects `IReadOnlyList<int[]>`. Imports support up to eight layers of records, lists and arrays combined.
Each call copies lists in order. An unbound tail or element raises
`instantiation_error`. An improper or cyclic list raises `type_error(list, X)`.
A null result, a null element or an exception reading the returned collection
raises `system_error` under the same exception rules as a provider call.

### Map a compound term to a record or class

Suppose an F# library defines a product and a function that adds three units.

```fsharp
namespace Shop.FSharp

type Product =
    { Name: string; Units: int }
    override this.ToString() = this.Name

module Stock =
    [<CompiledName("Restock")>]
    let restock (item: Product) = { item with Units = item.Units + 3 }
```

The inline form below works in a Modern `.dpli` file. For repeated layouts,
you can [share a named mapping](#share-a-mapping-between-imports-and-exports).

```prolog
:- clr_module('Rules').
:- clr_import('Shop.FSharp.Stock', 'Restock', restock/2,
    [in(record('Shop.FSharp.Product', product, [field('Name', atom), field('Units', int32)])),
     out(record('Shop.FSharp.Product', product, [field('Name', atom), field('Units', int32)]))]).
```

The query `restock(product(apple, 4), Updated)` binds `Updated` to `product(apple, 7)`.
The generated adapter calls the constructor with `"apple"` and `4`, invokes `Restock`,
then reads the result's `Name` and `Units` properties in declaration order. A second
import can use the same `product/2` term for a C# positional record or a VB.NET
class by naming its CLR type and properties in that import.

- Use a public, top-level, non-generic class in a referenced assembly. Specify 1–255
  distinct, directly declared public instance properties with public getters.
  Use exact case and a simple identifier for the functor and each property.
- For inputs, list fields in the order of the public constructor's parameters.
  Their types must match exactly. Check the order carefully when two fields have
  the same type. Outputs need only the getters.
- Each field accepts any import type, including another record. An array of records
  maps to a list of compound terms. For the reverse calling direction, see
  [typed record exports](#pass-records-through-a-typed-facade).
- An unbound input raises `instantiation_error`. An atomic input raises
  `type_error(compound, X)`. The wrong functor or arity in this example raises
  `domain_error('product/2', X)`. Nulls and ordinary constructor or getter
  exceptions raise `system_error`. Keep constructors and getters free of side effects.

For NativeAOT, the example overrides `ToString()` to return the product name.
The default F# record formatter pulled reflection into the test application and
triggered trimming warnings. The generated mapping accesses properties directly.

### Check the binding and handle errors

The SDK checks signatures at build time. `DPL2017` covers malformed imports
and project selections, including a missing mapping choice. `DPL2018` reports
StrictIso use and `DPL2019` reports conflicts with existing Prolog predicates. `DPL2020` reports an
invalid or duplicate declaration, including `clr_record/4` in StrictIso. `DPL2021`
reports invalid, unknown, cyclic or excessively large record references.
`DPL2022` reports a disallowed clause in a shared file or use of a shared file in StrictIso.
`DPL4003` reports duplicate registrations. `DPL4005` reports a missing type
or a selected assembly that does not own it. `DPL4006` and `DPL4007` report
signature mismatches and ambiguous bindings. `DPL4008` identifies an incompatible record class, constructor or property.
Running `dotnet prolog lint --contract pricing.dpli pricing.pl` checks the declaration
and the known inputs to its calls without loading the library. The CLI, editor and SDK
report [`DPL3056`](linting.md#clr-import-input-compatibility) at incompatible values.
If the argument count is wrong, [`DPL3057`](linting.md#clr-import-argument-count)
shows the expected signatures, including the final result argument.
Building the project also checks the CLR method against the referenced assembly.

Inputs are checked left to right. An unbound input raises `instantiation_error`, a wrong
term kind raises `type_error/2` and an out-of-range integer raises `representation_error/1`.
The method runs once per entry. Its result unifies with the last argument, so a mismatching
bound result fails normally and a boolean `false` can be a successful answer. Ordinary provider
exceptions become catchable `error(system_error, _)` terms. Cancellation and fatal runtime
errors propagate to the host. Backtracking cannot undo .NET side effects.

Imported predicates are available throughout the project and to code consulted on the same
engine. Only expose functions you trust that code to call. The SDK generates direct calls
before publication. Check the provider's own NativeAOT compatibility when publishing.
Standalone `plc` and `dotnet prolog run` do not load these contracts.

## Write a C# foreign predicate

A `.dplproj` automatically includes the foreign-predicate incremental generator; no additional
package or `Analyzer` item is required. Mark a non-generic public or internal static method with
`PrologPredicate`. It returns `bool` for success or failure and accepts a `ref PrologContext` followed
by exactly `Arity` `Cell` arguments:

```csharp
using DotProlog.Runtime;

internal static class CustomerPredicates
{
    [PrologPredicate(Module = "customer", Name = "write_customer", Arity = 1)]
    internal static bool WriteCustomer(ref PrologContext context, Cell customer)
    {
        context.Machine.Output.WriteLine(context.Format(customer));
        return true;
    }
}
```

This example registers `customer:write_customer/1`; omit `Module` for an unqualified predicate.
`PrologContext.Machine` exposes the current engine operations, including unification, and `Format`
renders a cell with the program's current operators. Cells and the context belong to the active call;
do not retain them after returning. Foreign code does not make an engine re-entrant or thread-safe.

Only deterministic (`det`) foreign predicates are supported. Invalid signatures, invalid names or
arities, duplicate registrations, and unsupported determinism produce positioned `DPL4001`–`DPL4004`
build diagnostics. Generated applications and facade `Create` paths install the static registry before
module installation and initialization. Registration uses direct delegates, not runtime reflection or
assembly scanning, and works for both compiled predicates and bytecode consulted at run time.

## Reference Prolog from another .NET language

Consumers reference a `.dplproj` as an ordinary project:

```xml
<ProjectReference Include="..\PricingRules\PricingRules.dplproj" />
```

The generated facade is ordinary .NET code, so C#, F#, and Visual Basic consume the same assembly.
The repository exercises all three languages against `samples/PricingRules`. Generated module
interfaces implement `IDisposable`. Parameterless `Create()` transfers ownership of its fresh engine
to the facade; `Create(engine)` leaves the caller-provided engine caller-owned in both cases. Dispose
facades deterministically, especially when using the parameterless factory.

### SDK language settings

| Property | Values and default |
|---|---|
| `DotPrologLanguageMode` | `modern` (default) or `strict-iso` |
| `DotPrologFlags` | Semicolon-separated `name=value` pairs overriding curated initial flags |

See [configure language modes and flags](how-to/configure-language.md) for project XML and CLI
commands, and the [language reference](language-guide.md#language-modes) for the mode contract.

The supported override is `double_quotes`. Both modes accept `codes`, `chars` and
`atom`. Modern also accepts `string`. The project setting, CLI and engine constructor
all select the initial value. A load unit restores its entering value on exit.
See [how nested loads handle directives](explanation/language-modes.md#defaults-and-local-directives-have-different-scopes).

Strings are interned beside atom text and live for the program's lifetime: like atoms, they are
never reclaimed, which is worth knowing for a long-running host that mints unbounded distinct
strings. Marshalled string terms reach .NET as `PrologString` values.

Generated code records its language mode and initial `double_quotes` value and refuses to install
into an engine that starts elsewhere. This keeps build-time validation and runtime consultation
under the same language contract.

## Engine lifetime and memory

Reuse an engine for repeated calls over a bounded vocabulary. Synchronous `PrologHost.Prove` and
`CallOnce` accept `params ReadOnlySpan<PrologInput>`; on C# 14, expanded arguments select this
allocation-saving overload. Existing array overloads remain available. `CallAll` continues to use
arrays for lazy enumeration. Detached output values still allocate as needed.

The heap is reset between top-level calls, and hosts that run untrusted or user-authored rules can
bound per-call memory through `Machine.Limits` (or `PrologEngine.Limits`) with a `MachineLimits`
record (`MaxHeapCells`, `MaxStackCells`, `MaxTrailEntries`, `MaxChoicePoints`). Every bound is
optional and defaults to `Array.MaxLength`; crossing a bound raises ISO `resource_error(memory)`,
which Prolog `catch/3` can handle and unwind. The program itself has a longer lifetime:

- Distinct atoms, string texts, floats, big integers, and rationals stay interned. Arithmetic can
  create these entries even when a result is discarded. `SymbolTable.AtomCount`, `FloatCount`,
  `BigIntegerCount`, and `RationalCount` expose their counts; atom and string text share a table.
- A suspended call retains dynamic clauses that were visible from its start through its last
  answer. Other machines can replace a clause repeatedly while that reader is paused. Batched
  collection can reclaim intermediate versions outside every reader's protected range.
  Resuming a call extends its range, so finish or dispose long-lived enumerations promptly.
- The built-in compiler also recycles privately owned bytecode and constant-pool ranges for
  retracted asserted and runtime-loaded dynamic clauses. Live code stays at its original address.
  Allocated arrays retain peak capacity; an old retained call can delay reuse.
- Static code, host-compiled goals, public `IRuntimeCompiler.CompileClause` results, and custom
  compiler output stay pinned. Build-time C#/IL methods also retain their existing lifetime.
  Repeated query compilation can therefore still grow a program.
- On a named reload, the engine recycles the private code of an ordinary directive it executes
  immediately, including when the directive throws or halts. Temporary heap cells used to copy
  source clauses are released after each copy. A suspended `clause/2` call can still finish
  reading its original static definition without retaining every intermediate replacement.
- Replaying a fixed set of named replacements reuses identical static code and queued goals,
  even across thousands of versions. Indexed predicates can also reuse unchanged clauses
  when other clauses in the same file and predicate change or move. Duplicate clauses
  still yield duplicate answers. Small clause indexes share storage across replacements.
  The engine groups lookup records by file and block size to reduce memory use when
  many clauses change. Each distinct block and ordered index still needs a record.
  Published code, constants, and indexes remain available for the program's lifetime.
  Extensions of installed compiled predicates bypass reuse. Addresses already returned
  to the host remain valid.
- Closing a file stream releases its table entry. Handles increase monotonically, so an old
  handle cannot access a different stream. An interrupted directive can still leave an
  explicitly opened stream live. Close it in the program or dispose the engine.

`BytecodeProgram.CodeLength` and `ConstantCount` expose the current code and constant append
positions, including reusable gaps. Private ranges released from the tail can reduce these counts;
they do not count cumulative historical emission or distinct values.

For services processing unbounded distinct input, use a fresh engine for each request or a bounded
batch, reinstall the static program, and carry application state through detached `PrologValue`
values or an external store. A request limit or a measured memory/count threshold can trigger rotation.
Finish or abandon enumeration before rotation. Dispose the old engine and release references to it,
its host, queries, machine, and program so the GC can collect them; disposal alone closes streams.
Cells and compiled goal addresses belong to their original program. Predicate handles belong to
the machine that bound them; another host over that same machine may use them. Calls reject
cross-machine, manually constructed, default, or modified handles with `ArgumentException`.

For reproducible growth and lookup measurements, run the benchmark project's `--profile-churn`
command described in [runtime performance measurements](explanation/runtime-performance.md).

## NativeAOT behavior

NativeAOT applications may consult previously unseen `.pl` files at run time. Those predicates are
parsed and compiled into internal bytecode for the existing virtual machine. DotProlog does not use
runtime Roslyn, `Reflection.Emit`, dynamic assembly loading, or reflection-based predicate
discovery on the NativeAOT path.

See [publish with NativeAOT](how-to/publish-nativeaot.md) for publishing and acceptance checks.
