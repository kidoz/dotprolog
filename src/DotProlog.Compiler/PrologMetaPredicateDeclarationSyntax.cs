using System.Globalization;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

internal static class PrologMetaPredicateDeclarationSyntax
{
    internal static bool TryNormalize(
        string directiveName,
        SyntaxTerm item,
        out PredicateIndicator indicator,
        out string template,
        out string signature
    )
    {
        indicator = default;
        template = string.Empty;
        signature = string.Empty;
        if (item is not CompoundTerm compound || !LintSyntax.TryPredicate(compound, grammar: false, out indicator))
        {
            return false;
        }

        var parts = new string[compound.Arity];
        for (var index = 0; index < compound.Arguments.Count; index++)
        {
            var argument = compound.Arguments[index];
            if (directiveName == "meta_predicate")
            {
                parts[index] = argument switch
                {
                    IntegerTerm { Value: >= 0 } extra => "G" + extra.Value.ToString(CultureInfo.InvariantCulture),
                    AtomTerm { Name: ":" } => "M",
                    _ => "O",
                };
                continue;
            }

            if (directiveName != "metapredicate")
            {
                return false;
            }

            if (argument is not AtomTerm { Name: ":" or "*" } mode)
            {
                return false;
            }

            parts[index] = mode.Name == ":" ? "M" : "O";
        }

        signature = string.Join(',', parts);
        for (var index = 0; index < parts.Length; index++)
            parts[index] = DisplayArgument(compound.Arguments[index]);
        template = $"{compound.Name}({string.Join(", ", parts)})";
        return true;
    }

    private static string DisplayArgument(SyntaxTerm argument) =>
        argument switch
        {
            AtomTerm atom => atom.Name,
            IntegerTerm integer => integer.Value.ToString(CultureInfo.InvariantCulture),
            VariableTerm variable => variable.Name,
            _ => LintSyntax.CanonicalForm(argument),
        };
}
