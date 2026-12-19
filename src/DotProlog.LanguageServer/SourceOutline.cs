using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

internal sealed record SourceOutline(
    string Text,
    IReadOnlyList<PrologSourceSymbol> Symbols,
    IReadOnlyList<PrologBuiltinHover> Hovers,
    PrologCompletionText CompletionText,
    IReadOnlyList<PrologCompletionIndex> Completions,
    IReadOnlyList<IReadOnlyList<PrologDefinitionSite>> Definitions,
    IReadOnlyList<PrologRenameAnalysis> Renames
)
{
    internal SourcePositions Positions { get; } = new(Text);

    // Merging independently analyzed roots deliberately drops edits with uncertain ownership.
    internal List<ResultArgumentFix> ResultFixes { get; } = [];

    internal sealed record Constructor(SourceSpan Name, ImportType Mapping);

    internal List<Constructor> Constructors { get; } = [];
    internal List<(int Offset, string Property)> FieldHints { get; } = [];
    internal bool StringLiterals { get; init; }
}
