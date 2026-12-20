# Run Prolog tests

Use a `.dplproj` test project for predicates that should be checked by `dotnet test`.

## Run the repository example

From the [repository root](build-and-test.md), build the task assembly and run the sample.

```console
dotnet build src/DotProlog.Build.Tasks
dotnet test --project samples/PricingTests/PricingTests.dplproj
```

The runner discovers zero-arity predicates whose names start with `test_`. Each test passes if
its goal succeeds and runs in a fresh engine. Check the summary for zero failures.

## Create your own test project

Use [a supported SDK](../getting-started.md#prerequisites) and the .NET 10 runtime.
In your projects directory, install the templates once and create the test project.

```console
dotnet new install DotProlog.Templates
dotnet new prolog-test -n PrologChecks
```

The template creates `tests.pl` with two tests. Leave it in place and save these
additional tests as `PrologChecks/extra.pl`.

```prolog
test_multiplication :-
    6 * 7 =:= 42.

test_reverse :-
    reverse([a, b, c], [c, b, a]).
```

Run from inside the project so the SDK finds its `global.json` and selects
Microsoft.Testing.Platform. Running from the parent directory without that setting
can produce `MSB1001: Unknown switch` for `--project`.

```sh
cd PrologChecks
dotnet test --project PrologChecks.dplproj
```

Expect four passing tests. Change `42` to `43` in `extra.pl` and rerun. Only
`test_multiplication` should fail. Restore `42` and check that all four pass again.

The template includes the Microsoft.Testing.Platform selection. When adding the project to a
solution, keep this setting in the solution-root `global.json`, alongside any SDK selection:

```json
{
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
```
