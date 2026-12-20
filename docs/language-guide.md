# Language reference {#language-guide}

DotProlog's `StrictIso` mode targets ISO/IEC 13211-1:1995 with Technical Corrigenda 1–3,
ISO/IEC 13211-2:2000, and ISO/IEC TS 13211-3:2025. The
[conformance tracker](reference/iso-conformance-tracker.md) records current coverage and its limits.
The [Part 1 ledger](reference/iso-part1-conformance.md) distinguishes the repository's 604-case
fixture, run in both modes with `double_quotes=codes`, from the independent Logtalk inventory.
The managed bytecode, direct IL and generated C# gates run 762 independent cases and
exclude one audit-only case. NativeAOT covers the consulted and generated C# paths. The
[Parts 2 and 3 ledger](reference/iso-parts2-3-conformance.md) records focused tests.
See [the compatibility policy](https://github.com/kidoz/dotprolog/blob/main/COMPATIBILITY.md) for execution-path limits.

## Language modes

DotProlog has two language modes.

| Mode | Predefined surface | Initial `double_quotes` | Character |
|---|---|---|---|
| `Modern` (default) | ISO core with [documented extensions](reference/modern-mode-tracker.md#extensions) | `chars` | Unicode code point |
| `StrictIso` | ISO Parts 1–3 inventory, with the same implementation-defined processor characteristics | `chars` | Unicode code point |

With `chars`, `"abc"` reads as `[a,b,c]`; with an explicit `codes` override, it reads as
`[97,98,99]`. In both modes, `"😀"` contains one character, `atom_length('😀', 1)` holds, and
`0'😀` is 128512.
Both modes accept `chars`, `codes` and `atom` for `double_quotes`. To enable the additional
`string` value, start Modern with `--flag double_quotes=string` or the equivalent project or
host override. Without that opt-in, setting it in Prolog raises a flag-value domain error.
Both modes enable character conversion by default.

The opt-in `StrictIso` mode restricts predefined language features to the explicit ISO Parts 1–3
inventory without changing implementation-defined defaults. An unreplaced extension predicate name
is absent from the strict database: calling it follows `unknown`, including
`existence_error(procedure, Name/Arity)` under the default flag. A program may define that name as
a static or dynamic procedure, in the same or another source unit. Implementation-specific syntax,
directives, flags, options, and control constructs are rejected; source preparation uses `DPL1018`
where that diagnostic applies, and runtime rejection is catchable.

Strict mode starts from the standardized operator table rather than the additional predefined
operators of Modern mode. A program may still define any operator permitted by `op/3`.

Initial overrides are available through the engine constructor, the CLI's repeatable
`--flag name=value`, and the SDK's `DotPrologFlags` property. A source `double_quotes`
directive applies to the [current load unit](explanation/language-modes.md#defaults-and-local-directives-have-different-scopes),
including inserted text. The former `extended` mode has been removed. Its starting
settings are `modern` with `double_quotes=codes`.

For a procedure, see [configure language modes and flags](how-to/configure-language.md).
For the design and text representation choices, see [language modes and text](explanation/language-modes.md).

## Terms and clauses

The reader supports variables, atoms, unbounded integers, rationals, finite floats, lists, structures, and
double-quoted text interpreted according to `double_quotes`. In the default mode, integer, radix,
and rational literals may group digits with an underscore and following layout: `1_000_000`.
Programs contain facts, rules, and directives:

```prolog
parent(ada, byron).
parent(byron, anne).

ancestor(X, Y) :-
    parent(X, Y).
ancestor(X, Y) :-
    parent(X, Z),
    ancestor(Z, Y).
```

The maximum compound arity is 255. Double-quoted text is a list of characters by default.
Modern also provides distinct string terms through predicates such as `atom_string/2`,
regardless of the current reading of double quotes.
See [strings and rationals](reference/iso-processor-characteristics.md#strings-and-rationals-in-modern)
for their printed forms, arithmetic behavior and use in stored clauses.

Both modes read `- 1`, `'-'1`, and `- /* comment */ 1` as the integer −1, in source and in
`number_chars/2` and `number_codes/2`. StrictIso requires parentheses around
an operator atom used as an operand, as in `X = (-)`. Modern also accepts
`X = -`. Back-quoted text denotes an atom in Modern and is a syntax error in StrictIso. See
[language modes and text](explanation/language-modes.md#some-text-reads-differently).

An operator name immediately followed by `(` can be a functor. For example,
both modes read `X = - '->'(a,b)` as `X = -('->'(a,b))`. The outer prefix
operator still has to fit the surrounding expression. Write `X = (\+ ;(a,b))`
because `\+` has priority 900 and the right operand of `=` allows at most 699.
Omitting those parentheses gives `DPL0004`.

## Arithmetic extensions

Both modes use finite floats and a single zero. Modern adds the following
evaluable names to expressions in `is/2` and arithmetic comparisons.
StrictIso reports `type_error(evaluable, Name/Arity)` for these extensions.

| Expression | Result in Modern |
|---|---|
| `e` | Euler's number as a float |
| `max_tagged_integer`, `min_tagged_integer` | The [limits of the compact integer representation](reference/iso-processor-characteristics.md#representation-limits). Integers can exceed these limits. |
| `integer(X)` | Rounds to the nearest integer, with ties away from zero |
| `X rdiv Y` | Exact division of integers or rationals. For example, `1 rdiv 3` gives `1r3` and `6 rdiv 3` gives `2`. |
| `numerator(X)`, `denominator(X)` | The reduced components of an integer or rational. An integer has denominator 1. |
| `rational(X)`, `rationalize(X)` | For a float, the exact fraction and a simple fraction that rounds back to the float, respectively. Both preserve integers and rationals. |
| `inf`, `infinite` | Raises `evaluation_error(float_overflow)` |
| `nan` | Raises `evaluation_error(undefined)`, even in `nan =:= nan` |

These names are ordinary atoms outside arithmetic. For example,
`between(1, inf, X)` generates successive integers starting at 1.

## Control and errors

The extended control surface includes conjunction, disjunction, if-then-else, soft cut, negation
as failure, cut, `call/1..8`, `once/1`, `repeat/0`, and `ignore/1`. Strict mode excludes soft cut
and `ignore/1`.

In plain source, a definition of a native extension such as `between/3` takes
precedence over the built-in. Direct calls and `call/1` see the definition even
when a later consultation supplies it.

A user-defined `'*->'/2` takes ordinary arguments. For example, given the fact
`'*->'(1, first).`, the query `findall(X, ('*->'(1, X) ; X = other), Xs)`
binds `Xs` to `[first,other]`. Without a user definition, Modern interprets
`(Condition *-> Then ; Else)` as soft cut. Once the condition succeeds, the
else branch is excluded. StrictIso requires a user definition for the quoted
predicate and rejects the built-in control.

Engine errors are catchable `error(Formal, Context)` terms:

```prolog
safe_divide(X, Y, Result) :-
    catch(
        Result is X / Y,
        error(evaluation_error(zero_divisor), _),
        Result = undefined
    ).
```

Ordinary Prolog failure and backtracking do not use CLR exceptions.

## Solutions and the database

`findall/3`, `bagof/3` and `setof/3` collect solutions. Modern also provides
`forall/2` to check a condition for every solution and `aggregate_all/3` to combine results.
Dynamic predicates support `asserta/1`, `assertz/1`, `retract/1`, `retractall/1`, `clause/2`, and
`abolish/1`.

`findall(Template, Goal, Answers)` returns one list and uses `[]` when `Goal` has no solutions.
`bagof(Template, Goal, Answers)` instead groups answers by each free variable in `Goal` and fails
when a group has no solutions. For example, with `kind(apple, fruit)`, `kind(pear, fruit)`, and
`kind(carrot, vegetable)`, backtracking over `bagof(Item, kind(Item, Kind), Items)` produces:

```text
Kind = fruit,     Items = [apple,pear]
Kind = vegetable, Items = [carrot]
```

Quantify a variable with `^` when it should not create groups:
`bagof(Item, Kind^kind(Item, Kind), Items)`. `setof/3` uses the same grouping rules, then sorts each
group in standard order and removes duplicates.

Modern also supplies a callable `(^)/2`. When executed as a goal, `Left^Goal`
ignores `Left` and runs `call(Goal)` with its bindings, alternatives and
errors. For example, `findall(X, fail^(X=a;X=b), L)` gives `L = [a,b]`.
Only leading quantifiers in the goal of `bagof/3` or `setof/3` remove
variables from grouping. In arithmetic, `2^3` still means exponentiation.
StrictIso provides the quantifier and exponentiation uses. Calling `(^)/2`
directly there requires a user definition.

```prolog
:- dynamic(item/1).

item(first).
item(second).
```

Dynamic predicates use the logical update view. Each call sees the clauses that existed when
it began. For example, if you abolish a predicate after the first answer from `clause/2` or
`retract/1`, backtracking still returns the remaining original matches. A fresh call sees the
updated database.

When you assert a rule such as `assertz((deny(G) :- \+ G))`, the database keeps
the variable shared between the head and negation. For example,
`clause(deny(X), Body)` gives `Body = (\+ X)`. Calling `deny(fail)` succeeds,
and calling `deny(true)` fails. The argument of `\+` is checked when the rule
reaches it.

## Modules, grammars, and operators

ISO modules separate their interface from one or more bodies:

```prolog
:- module(values).
:- export(value/1).
:- end_module(values).

:- body(values).
value(ok).
:- end_body(values).
```

Interfaces use `export/1`, `reexport/1,2`, and `metapredicate/1`; bodies use `import/1,2`.
`Module:Goal` selects a module explicitly. Operators, character conversions, flags, term I/O,
database operations, and meta-arguments all observe the calling module. Conflicting visibility,
missing interfaces, invalid exports, and implicit modification of imports are rejected.

In a host query, `user:op(500, xfx, joins)` makes `writeq(joins(a,b))` print
`a joins b`. A later query can also use `a joins b` directly. Plain calls and
`user:` share the same operators, character conversions and flags, including
when you declare an explicit `user` interface.

You can load an interface and its bodies from separate files. Load the interface
first. An import applies to the whole module once its body loads, including calls
written in an earlier body. For example, if an earlier body defines
`read_value(X) :- value(X).`, a later body can supply `:- import(values, value/1).`
Load that body before calling `read_value/1`. Operators, character conversions
and flags set in a body carry forward to later bodies of the same module.

Use `:- discontiguous(value/1).` before the first clause when the clauses
of `value/1` are separated in one source text, including across module bodies.
If several files contribute clauses, put `:- multifile(value/1).` in each file.
Calls try the clauses in preparation order. A cut in an earlier clause can
discard alternatives from a later body or file.

A declaration such as `:- metapredicate(inspect(:, *)).` exports `inspect/2`.
The `:` marks a module-sensitive argument and the `*` marks ordinary data.
Suppose the body defines `inspect(Goal, Goal).` and `client` imports it.
In `client`, `inspect(task, Seen)` binds `Seen` to `client:task`.
With `G = other:task, inspect(G, Seen)`, the result is `other:task`.
Forwarding the goal through another metapredicate preserves that qualifier.

Use `predicate_property(findall(_, _, _), metapredicate(Template))` to
inspect a built-in template. It yields `findall(*, :, *)`, so only the
second argument receives the calling module. You can also ask for a
single mode with `predicate_property(findall(_, _, _), metapredicate(findall(*, M, *)))`.
This binds `M` to `:`. An invalid pattern such as `defined_in(42)` raises
`domain_error(predicate_property, defined_in(42))`. A valid pattern that
doesn't match simply fails.

If `left` and `right` both reexport `p/1` from `origin`, a client can use
`:- import([left, right]).` Calls to `p/1` produce the same solutions as a single
import. In the client, `predicate_property(p(_), imported_from(M))` yields
`left` and `right` on backtracking, while `predicate_property(p(_), defined_in(M))`
yields `origin` once. The `exported` property holds in `origin`, `left` and `right`,
and fails in the client. If `left` and `right` each define their own `p/1`, the
second import conflicts with the first.

`current_module(M)` includes a module as soon as its interface is loaded,
even before it has a body. Both `current_module/1` and `predicate_property/2`
keep the answers that matched when the call began. For example, if you add an
import while collecting `imported_from(M)` answers, a fresh call sees the
new supplier. Backtracking through the original call still yields only the
original suppliers.

Use `current_predicate(origin:Name/Arity)` to list the procedures visible in
`origin`. Each indicator appears once, even when two import paths lead to it.
A quoted atom such as `'origin:p'` names a single predicate in its own right.
Use `origin:p(X)` to call `p/1` in the module. If the head is invalid,
`clause(origin:42, _)` reports `type_error(callable, origin:42)`.

ISO exports require an import or qualification in either mode. An explicit ISO import
in `user` takes precedence over a plain alias from Modern's `module/2` extension.
Once a call reaches `origin:p/1`, its body looks up local helpers in `origin`.
For example, `origin:set_prolog_flag(unknown, fail)` makes an undefined helper
fail there. The client keeps its own setting. If `origin` abolishes `p/1`, a
new call from `client` follows the client's `unknown` flag.

For dynamic predicates, use the defining module for clause access and updates.
For example, after importing `p/1` through `left`, the client can append a fact with
`predicate_property(p(_), defined_in(M)), assertz(M:p(new))`. The unqualified
`assertz(p(new))` raises `permission_error(modify, implicit, p/1)` in the client.
Qualifying the head with `left` still names a reexporter. The same rules apply to
ISO imports in the default `user` module.

A rule can defer both the module and the goal until it runs. For example, inside
an ISO module, `first(M, Goal) :- M:(Goal, !).` calls `Goal` in `M` and commits
to its first answer. The cut also rules out later clauses of `first/2`.
Inspecting this rule with `clause/2` gives the body `(call(M:Goal), !)`, with
the same variables as the head.

In `call(values:(pick(X), !))`, the cut keeps only the first answer from
`values:pick/1`. The caller can still backtrack into alternatives outside
`call/1`. In `values:catch(source:read_item(X), missing, pick(X))`, the
protected goal runs in `source`. If it throws `missing`, the recovery goal
runs in `values` and can return every answer from `values:pick/1`.

Module qualification preserves the protection of built-ins and control constructs.
For example, `assertz(values:write(x))` raises
`permission_error(modify, static_procedure, write/1)` and leaves `values` unchanged.

An ISO module can define and export its own `length/2`, `reverse/2` or
`member//0`. The grammar rule `member --> [local].` defines `member/2` in
that module. Import it with `:- import(my_lists, member//0).` or call it
with `my_lists:phrase(member, [local])`. In Modern, modules with no such
definition or import still see the bundled Prolog library.

Modern mode retains `module/2`, `use_module/1,2`, and `meta_predicate/1` as
compatibility extensions. StrictIso requires the standard Part 2 forms.

In a Modern compatibility module, a local or imported predicate can replace
`phrase/2` or `phrase/3`. Direct calls, explicit module calls and goals built at
runtime use the replacement's argument modes. For example, with the fact
`phrase(payload, ok).` in module `m`, both `m:phrase(payload, ok)` and
`G = phrase(payload, ok), m:G` succeed. The atom `payload` is data.

Ordinary calls to `^/2` follow module lookup. Modern's predefined `^/2` calls its
right operand in the caller's module. A local or imported definition determines
its own argument modes. In `bagof(X, K^row(K, X), Xs)`, the predefined collector
treats `K` as existential and calls `row/2` even if the module defines `^/2`.
`setof/3` and Modern's `aggregate/3,4` also consume leading qualifiers.

Definite clause grammars use `-->/2` and run through `phrase/2,3`. This grammar compares
numeric character codes. Convert text to codes first so it works with either mode's defaults.

```prolog
digits([D | Ds]) --> [D], { D >= 0'0, D =< 0'9 }, digits(Ds).
digits([]) --> [].

parse_digits(Atom, Digits) :-
    atom_codes(Atom, Codes),
    phrase(digits(Digits), Codes).
```

For example, `parse_digits('427', Digits)` gives `Digits = [52,50,55]`.

Part 3 terminal pushback (semicontexts) is supported:

```prolog
look_ahead(X), [X] --> [X].
```

`dynamic/1`, `multifile/1`, and `discontiguous/1` accept `Name//Arity` indicators.
For example, `:- dynamic(token//1).` declares `token/3`. The two additional
arguments hold the input list and the remainder. The largest supported grammar
arity is 253. A malformed indicator or improper list invalidates the whole directive.

Grammar rules and ordinary clauses for the expanded predicate run in source order.
You can inspect or remove a dynamically added rule using its expanded head.

```prolog
?- assertz((token(X) --> [X])), phrase(token(a), [a]).
true.
?- clause(token(X, Input, Rest), Body).
Body = (Input = [X|Rest]).
?- retract((token(_, _, _) :- _)).
true.
```

In either mode, `assertz(words:(late --> phrase(local)))` looks up `local//0`
in `words` when the rule runs. You can inspect the expansion with
`clause(words:late(S,T), Body)`. The body is `phrase(local,S,T)`.

A cut inside braces commits the surrounding grammar rule. A cut inside
`phrase(!)` commits only the nested grammar call. For example, after
`([a] ; [b])`, `{true,!}` keeps only the first answer during generation,
while `phrase(!)` leaves both answers available.

A grammar head cannot name a grammar control or expand to a predefined procedure.
Modern treats `(:)//2` and `(*->)//2` as grammar controls. StrictIso allows them
as ordinary non-terminals, including in module bodies.

In Modern, `phrase((m:([pre], token), suffix), Input)` matches `pre`, calls
`token//0` in `m`, then calls `suffix//0` in the caller's module. Qualification
has the same scope in a source rule, an asserted rule and a runtime grammar.

Both forms of `phrase` accept a list, a partial list or a variable as input.
An improper or cyclic input raises `type_error(list, Input)`. A list of terminals
in the grammar body must be complete. For example, `phrase([a], [a|T], R)`
leaves `T` and `R` sharing a variable, while `phrase([a|T], [a])` raises
`instantiation_error` if `T` is unbound.

The three-argument form unifies the requested remainder after each answer.
If it does not match, execution backtracks to the next available grammar answer.
The two-argument form requests an empty remainder.

A number used directly as a grammar body, as in `phrase(17, [])`, raises
`type_error(callable, 17)`. Inside braces the number becomes part of the
expanded goal. For `phrase({17}, [])` the error is
`type_error(callable, (17, [] = Rest))`, where `Rest` is fresh. This check
happens before any goal in the expansion runs.

`op/3` changes the program-owned operator table used by both reading and writing terms.
See the [initial operator table](reference/iso-processor-characteristics.md#initial-operator-table)
for the 15 Modern additions, their priorities and examples of how they group.

## Streams and text

DotProlog provides text and binary streams, stream aliases and properties, repositioning for
supported streams, configurable end-of-file actions, term I/O, character and character-code I/O,
and byte I/O.

Modern's `print/1,2` displays terms without quoting atoms. To read a term
back, use `writeq/1,2` with matching syntax and operators. See
[reading written terms](explanation/language-modes.md#reading-written-terms).

In Modern, `write_term(f(a,[b,c]), [spacing(next_argument)])` prints
`f(a, [b, c])`. The default `spacing(standard)` prints `f(a,[b,c])`.
Omit this option in StrictIso. See [text and syntax](reference/iso-processor-characteristics.md#text-and-syntax)
for option errors, layout and end-of-input rules.

The standard library also includes list processing, sorting, higher-order predicates, atom and
number conversion, term inspection, arithmetic, formatting, standard-order comparison, ordered
sets, AVL association lists, and the `library(error)` validation predicates around `must_be/2`.

Modern's `sumlist(List, Sum)` is an alias for `sum_list/2`. It checks for a
proper list, then evaluates the elements from left to right with `is/2`,
starting at integer zero. For example, `sumlist([1+2,4], S)` gives `S = 7`.
The result unifies with `Sum`, so `sumlist([1], 1.0)` fails. An open list
raises `instantiation_error`, an improper list raises `type_error(list, List)`,
and expression errors propagate. StrictIso supplies neither alias.

## Known limits

- Bytecode, generated C#, and direct IL use first-argument indexing for static predicates.
  Bound calls skip incompatible clauses, preserve source order and variable-headed fallback, and
  leave no choice point when only one clause can match. Large tables use keyed buckets; unbound
  calls enumerate the clauses in order. Dynamic predicates filter their clause lists by key.
- Runtime-loaded source compiles to DotProlog bytecode, not new CLR IL.
- Build-time source compiles to direct-threaded generated C# blocks sharing the same explicit
  machine state as runtime bytecode.
- Constraint solving, tabling, and attributed variables are outside the current scope.

For the detailed and continually updated compatibility record, see
[COMPATIBILITY.md on GitHub](https://github.com/kidoz/dotprolog/blob/main/COMPATIBILITY.md).

Portable source packages can supply explicit `use_module(library(Name))` aliases in Modern mode.
See [the package guide](how-to/manage-packages.md) for restoration and engine compatibility limits.
