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
    private Dictionary<SyntaxTerm, (DoubleQuotesMode Mode, bool CodePoints, SyntaxTerm Clause)>? _rewrites;

    internal bool RequiresLiveRead { get; set; }

    internal void Register(SyntaxTerm clause, int depth, string? fileName) =>
        (_sites ??= new(ReferenceEqualityComparer.Instance))[clause] = (depth, fileName);

    internal (int Depth, string? FileName) SiteOf(SyntaxTerm clause) =>
        _sites is not null && _sites.TryGetValue(clause, out var site) ? site : (0, null);

    internal void BeginValidation() => _pass = Pass.Validation;

    internal void UseValidatedClauses() => _pass = Pass.Publication;

    internal SyntaxTerm Normalize(SyntaxTerm raw, DoubleQuotesMode mode, bool codePoints)
    {
        // Publication visits the same clause objects after a successful full validation.
        // An unchanged clause contained no reader strings, whatever the quote mode.
        if (_pass == Pass.Publication)
        {
            if (_rewrites is null || !_rewrites.TryGetValue(raw, out var saved))
                return raw;
            if (saved.Mode == mode && saved.CodePoints == codePoints)
                return saved.Clause;
        }

        var clause = TermNormalizer.Normalize(raw, mode, codePoints);
        if (_pass == Pass.Validation && !ReferenceEquals(raw, clause))
            (_rewrites ??= new(ReferenceEqualityComparer.Instance))[raw] = (mode, codePoints, clause);
        return clause;
    }
}
