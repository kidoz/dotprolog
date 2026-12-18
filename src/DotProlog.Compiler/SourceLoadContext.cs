using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>Source locations and normalization results for a single parse.</summary>
internal sealed class SourceLoadContext
{
    private enum Pass
    {
        Ordinary,
        Validation,
        Publication,
    }

    private Pass _pass;
    private Dictionary<SyntaxTerm, (int Depth, string? FileName)>? _sites;
    private Dictionary<SyntaxTerm, (DoubleQuotesMode Mode, bool CodePoints, SyntaxTerm? Clause)>? _quoted;

    internal bool RequiresLiveRead { get; set; }

    // Only the reader can mark a clause. The same entry can hold its conversion
    // if validation and publication share this parse.
    internal void RegisterQuoted(SyntaxTerm clause) => (_quoted ??= new(ReferenceEqualityComparer.Instance))[clause] = default;

    internal void Register(SyntaxTerm clause, int depth, string? fileName) =>
        (_sites ??= new(ReferenceEqualityComparer.Instance))[clause] = (depth, fileName);

    internal (int Depth, string? FileName) SiteOf(SyntaxTerm clause) =>
        _sites is not null && _sites.TryGetValue(clause, out var site) ? site : (0, null);

    internal void BeginValidation() => _pass = Pass.Validation;

    internal void UseValidatedClauses() => _pass = Pass.Publication;

    internal SyntaxTerm Normalize(SyntaxTerm raw, DoubleQuotesMode mode, bool codePoints)
    {
        if (_quoted is null || !_quoted.TryGetValue(raw, out var saved))
            return raw;
        if (_pass == Pass.Publication && saved.Clause is not null && saved.Mode == mode && saved.CodePoints == codePoints)
            return saved.Clause;

        var clause = TermNormalizer.NormalizeQuoted(raw, mode, codePoints);
        if (_pass == Pass.Validation)
            _quoted[raw] = (mode, codePoints, clause);
        return clause;
    }
}
