using DotProlog.Syntax;

namespace DotProlog.CodeGen.CSharp;

/// <summary>A static CLR method imported as an unqualified predicate.</summary>
/// <param name="TypeName">Namespace-qualified CLR type.</param>
/// <param name="MethodName">Case-sensitive metadata name.</param>
/// <param name="PredicateName">Unqualified Prolog name.</param>
/// <param name="Signature">Types in argument order, with the return type last.</param>
/// <param name="Span">Location of the declaration in its contract.</param>
public sealed record ContractImport(
    string TypeName,
    string MethodName,
    string PredicateName,
    IReadOnlyList<ImportType> Signature,
    SourceSpan Span
);
