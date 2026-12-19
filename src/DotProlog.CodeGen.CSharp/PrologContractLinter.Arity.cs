using DotProlog.Compiler;
using DotProlog.Syntax;

namespace DotProlog.CodeGen.CSharp;

public static partial class PrologContractLinter
{
    private static Diagnostic? ArityWarning(
        PrologLintProgramModel model,
        IGrouping<(SourceSpan Range, PredicateIndicator Predicate), PrologCallSite> calls,
        IEnumerable<PredicateIndicator> candidates,
        IReadOnlyDictionary<PredicateIndicator, ContractImport?> methods,
        CancellationToken token
    )
    {
        var first = calls.First();
        var name = ContractImport.PredicateText(first.Predicate.Name);
        List<string> signatures = [];
        foreach (var candidate in candidates)
        {
            token.ThrowIfCancellationRequested();
            // The suggested arity must itself resolve to a unique import in every context.
            if (
                methods[candidate] is not { } method
                || BuiltinHelpCatalog.IsControl(candidate)
                || calls.Any(call => call.CallingModule is not { } module || model.Resolve(module, candidate).Known)
            )
                continue;
            if (signatures.Count == 4)
            {
                signatures.Add("another visible overload");
                break;
            }
            signatures.Add($"{name}/{candidate.Arity} as {Signature(name, method)}");
        }
        if (signatures.Count == 0)
            return null;

        return new Diagnostic(
            LintDiagnosticIds.ContractImportArityMismatch,
            DiagnosticSeverity.Warning,
            $"No CLR import matches {name}/{first.Predicate.Arity}. Try {string.Join(" or ", signatures)}. The last argument receives the return value.",
            first.Range,
            first.FileName
        );
    }

    private static string Signature(string name, ContractImport method)
    {
        // Keep the result visible even for a very wide static method.
        var types = method.Signature;
        List<string> arguments = [];
        for (var index = 0; index < types.Count - 1; index++)
        {
            if (index == 8)
            {
                arguments.Add("…");
                break;
            }
            arguments.Add($"in({types[index].Describe().Term})");
        }
        arguments.Add($"out({types[^1].Describe().Term})");
        return $"{name}({string.Join(", ", arguments)})";
    }
}
