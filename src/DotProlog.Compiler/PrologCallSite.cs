using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

internal sealed record PrologCallSite(
    string FileName,
    SourceSpan Range,
    PredicateIndicator Predicate,
    string? CallingModule,
    string? DefinitionModule,
    bool Grammar,
    PrologBuiltinDocumentation? Documentation,
    int Context,
    bool IsUndefined,
    CompoundTerm? Goal,
    PrologLintProgramModel.ClauseContext EnclosingClause
)
{
    internal DoubleQuotesMode DoubleQuotes => EnclosingClause.DoubleQuotes;
}
