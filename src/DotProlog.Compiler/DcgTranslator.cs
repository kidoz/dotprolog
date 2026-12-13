using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>
/// Translates a definite clause grammar rule, <c>Head --&gt; Body</c>, into the ordinary clause the
/// compiler already knows how to lower.
/// </summary>
/// <remarks>
/// <para>
/// The translation threads a difference list through the body. Every non-terminal gains two
/// arguments — the list before it and the list after it — so <c>greeting --&gt; [hello], name</c>
/// becomes <c>greeting(S0, S) :- S0 = [hello|S1], name(S1, S)</c>. Nothing about the engine changes;
/// a grammar is ordinary Prolog once this has run.
/// </para>
/// <para>
/// An element that consumes nothing — <c>{Goal}</c>, <c>!</c>, the empty list — emits an explicit
/// <c>S0 = S</c> rather than being threaded through the same variable. That costs one unification
/// and keeps the translation a local rewrite of each element, which is what makes it readable.
/// </para>
/// </remarks>
internal sealed class DcgTranslator
{
    /// <summary>
    /// A name no lexer can produce, so a generated variable can never collide with one the grammar
    /// wrote. Variables are keyed by name when a clause is compiled, and a collision would silently
    /// merge two of them.
    /// </summary>
    private const string VariablePrefix = "_S$";

    private readonly List<Diagnostic> _diagnostics;
    private readonly string? _fileName;
    private readonly bool _strictIso;
    private int _next;

    private DcgTranslator(List<Diagnostic> diagnostics, string? fileName, PrologLanguageMode languageMode)
    {
        _diagnostics = diagnostics;
        _fileName = fileName;
        _strictIso = languageMode == PrologLanguageMode.StrictIso;
    }

    /// <summary>
    /// Translates a grammar rule into a head and body. Returns <see langword="false"/> and reports a
    /// diagnostic when the rule cannot be translated.
    /// </summary>
    internal static bool TryTranslate(
        CompoundTerm rule,
        List<Diagnostic> diagnostics,
        string? fileName,
        PrologLanguageMode languageMode,
        out SyntaxTerm head,
        out SyntaxTerm body
    )
    {
        var translator = new DcgTranslator(diagnostics, fileName, languageMode);
        return translator.Translate(rule, out head, out body);
    }

    private bool Translate(CompoundTerm rule, out SyntaxTerm head, out SyntaxTerm body)
    {
        head = rule;
        body = rule;

        var left = rule.Arguments[0];
        SyntaxTerm pushback = new AtomTerm(TermReader.EmptyListAtom, rule.Span);
        var hasPushback = false;

        // Head, PushBack --> Body puts PushBack back onto the input after the body has run.
        if (left is CompoundTerm { Name: ",", Arity: 2 } withPushback)
        {
            left = withPushback.Arguments[0];
            pushback = withPushback.Arguments[1];
            hasPushback = true;
        }

        if (left is not (AtomTerm or CompoundTerm))
        {
            Report(left, "A grammar rule head must be a non-terminal.");
            return false;
        }

        if (IsGrammarControl(left))
        {
            Report(left, "A grammar rule head may not be a grammar control construct.");
            return false;
        }

        var start = NewVariable(rule.Span);
        var end = NewVariable(rule.Span);

        head = AddArguments(left, start, end);

        if (!hasPushback)
        {
            return TryTranslateBody(rule.Arguments[1], start, end, out body);
        }

        // With a pushback list the body stops at an intermediate point and the pushback is matched
        // from the rule's own end, so that what it names is left in front of whatever comes next.
        var middle = NewVariable(rule.Span);
        if (!TryTranslateBody(rule.Arguments[1], start, middle, out var inner))
        {
            return false;
        }

        if (!TryTranslateSemicontext(pushback, end, middle, out var pushed))
        {
            return false;
        }

        body = Conjunction(inner, pushed, rule.Span);
        return true;
    }

    private bool IsGrammarControl(SyntaxTerm head) =>
        head switch
        {
            AtomTerm { Name: "[]" or "!" } => true,
            CompoundTerm { Name: "," or ";" or "|" or "->" or ".", Arity: 2 } => true,
            CompoundTerm { Name: "*->" or ":", Arity: 2 } => !_strictIso,
            CompoundTerm { Name: "\\+" or "{}" or "call" or "phrase", Arity: 1 } => true,
            _ => false,
        };

    private bool TryTranslateSemicontext(SyntaxTerm semicontext, SyntaxTerm start, SyntaxTerm end, out SyntaxTerm goal)
    {
        if (semicontext is not AtomTerm { Name: "[]" } and not CompoundTerm { Name: ".", Arity: 2 })
        {
            goal = semicontext;
            Report(semicontext, "A grammar rule semicontext must be a terminal sequence.");
            return false;
        }

        return TryTranslateTerminals(semicontext, start, end, out goal);
    }

    private bool TryTranslateBody(SyntaxTerm element, SyntaxTerm start, SyntaxTerm end, out SyntaxTerm goal)
    {
        goal = element;

        // The right-hand side of a sequence, a choice, or a condition continues the body. It is
        // followed by this loop rather than by a recursive call, so a body of any length costs a
        // bounded number of frames. What each link contributes is closed over the links after it.
        Stack<(string Name, SyntaxTerm First, SourceSpan Span)> links = new();
        var follows = true;

        while (follows)
        {
            follows = false;

            switch (element)
            {
                // A variable non-terminal is only known at run time, so it goes through phrase/3.
                case VariableTerm:
                    goal = new CompoundTerm("phrase", [element, start, end], element.Span);
                    break;

                case StringTerm text:
                    element = TermNormalizer.Normalize(text, codePoints: true);
                    follows = true;
                    break;

                // A string literal in a grammar body matches its code list even when double_quotes
                // is string — SWI-Prolog 10's probed behavior.
                case StringValueTerm text:
                    element = TermNormalizer.Normalize(new StringTerm(text.Value, text.Span), codePoints: true);
                    follows = true;
                    break;

                case AtomTerm { Name: "[]" }:
                    goal = Unify(start, end, element.Span);
                    break;

                case AtomTerm { Name: "!" }:
                    goal = Conjunction(element, Unify(start, end, element.Span), element.Span);
                    break;

                case CompoundTerm { Name: "{}", Arity: 1 } braced:
                    goal = Conjunction(braced.Arguments[0], Unify(start, end, element.Span), element.Span);
                    break;

                case CompoundTerm { Name: ".", Arity: 2 }:
                    if (!TryTranslateTerminals(element, start, end, out goal))
                    {
                        return false;
                    }

                    break;

                case CompoundTerm { Name: ",", Arity: 2 } conjunction:
                {
                    var middle = NewVariable(element.Span);
                    if (!TryTranslateBody(conjunction.Arguments[0], start, middle, out var first))
                    {
                        return false;
                    }

                    links.Push((",", first, element.Span));
                    (element, start) = (conjunction.Arguments[1], middle);
                    follows = true;
                    break;
                }

                case CompoundTerm
                {
                    Name: ";",
                    Arity: 2,
                    Arguments: [CompoundTerm { Name: "*->", Arity: 2 } softIfThen, SyntaxTerm alternative],
                } when !_strictIso:
                {
                    var middle = NewVariable(element.Span);
                    if (
                        !TryTranslateBody(softIfThen.Arguments[0], start, middle, out var condition)
                        || !TryTranslateBody(softIfThen.Arguments[1], middle, end, out var then)
                    )
                    {
                        return false;
                    }

                    // Both branches of the disjunction consume the same input.
                    links.Push((";", new CompoundTerm("*->", [condition, then], element.Span), element.Span));
                    element = alternative;
                    follows = true;
                    break;
                }

                // Both branches of a disjunction consume the same input and leave the same remainder.
                case CompoundTerm { Name: ";" or "|", Arity: 2 } alternatives:
                {
                    if (!TryTranslateBody(alternatives.Arguments[0], start, end, out var left))
                    {
                        return false;
                    }

                    links.Push((";", left, element.Span));
                    element = alternatives.Arguments[1];
                    follows = true;
                    break;
                }

                case CompoundTerm { Name: "->", Arity: 2 } ifThen:
                {
                    var middle = NewVariable(element.Span);
                    if (!TryTranslateBody(ifThen.Arguments[0], start, middle, out var condition))
                    {
                        return false;
                    }

                    links.Push(("->", condition, element.Span));
                    (element, start) = (ifThen.Arguments[1], middle);
                    follows = true;
                    break;
                }

                case CompoundTerm { Name: "*->", Arity: 2 } softIfThen when !_strictIso:
                {
                    var middle = NewVariable(element.Span);
                    if (!TryTranslateBody(softIfThen.Arguments[0], start, middle, out var condition))
                    {
                        return false;
                    }

                    links.Push(("*->", condition, element.Span));
                    (element, start) = (softIfThen.Arguments[1], middle);
                    follows = true;
                    break;
                }

                // Negation consumes nothing, whether or not the goal inside it would have.
                case CompoundTerm { Name: "\\+", Arity: 1 } negation:
                {
                    var inner = new CompoundTerm(
                        "phrase",
                        [negation.Arguments[0], start, NewVariable(element.Span)],
                        element.Span
                    );

                    goal = Conjunction(
                        new CompoundTerm("\\+", [inner], element.Span),
                        Unify(start, end, element.Span),
                        element.Span
                    );
                    break;
                }

                case CompoundTerm { Name: "call", Arity: 1 } call:
                    goal = new CompoundTerm("call", [.. call.Arguments, start, end], element.Span);
                    break;

                case CompoundTerm { Name: "phrase", Arity: 1 } phrase:
                    goal = new CompoundTerm("phrase", [.. phrase.Arguments, start, end], element.Span);
                    break;

                case CompoundTerm { Name: ":", Arity: 2 } qualified when !_strictIso:
                    links.Push((":", qualified.Arguments[0], element.Span));
                    element = qualified.Arguments[1];
                    follows = true;
                    break;

                case AtomTerm
                or CompoundTerm:
                    goal = AddArguments(element, start, end);
                    break;

                default:
                    Report(element, "A grammar rule body may not contain a number.");
                    return false;
            }
        }

        while (links.TryPop(out var link))
        {
            goal = new CompoundTerm(link.Name, [link.First, goal], link.Span);
        }

        return true;
    }

    /// <summary>
    /// Matches a list of terminals by unifying the input with them followed by the remainder, so
    /// <c>[a, b]</c> becomes <c>S0 = [a, b|S]</c> and consumes both in one step.
    /// </summary>
    private bool TryTranslateTerminals(SyntaxTerm list, SyntaxTerm start, SyntaxTerm end, out SyntaxTerm goal)
    {
        List<SyntaxTerm> terminals = [];
        var current = list;

        while (current is CompoundTerm { Name: ".", Arity: 2 } cons)
        {
            terminals.Add(cons.Arguments[0]);
            current = cons.Arguments[1];
        }

        if (current is not AtomTerm { Name: "[]" })
        {
            goal = list;
            Report(list, "A list of terminals in a grammar rule must be a proper list.");
            return false;
        }

        var matched = end;
        for (var i = terminals.Count - 1; i >= 0; i--)
        {
            matched = new CompoundTerm(TermReader.ListFunctor, [terminals[i], matched], list.Span);
        }

        goal = Unify(start, matched, list.Span);
        return true;
    }

    private static SyntaxTerm AddArguments(SyntaxTerm nonTerminal, SyntaxTerm start, SyntaxTerm end) =>
        nonTerminal switch
        {
            AtomTerm atom => new CompoundTerm(atom.Name, [start, end], atom.Span),
            CompoundTerm compound => new CompoundTerm(compound.Name, [.. compound.Arguments, start, end], compound.Span),
            _ => nonTerminal,
        };

    private static CompoundTerm Conjunction(SyntaxTerm first, SyntaxTerm second, SourceSpan span) =>
        new(",", [first, second], span);

    private static CompoundTerm Unify(SyntaxTerm left, SyntaxTerm right, SourceSpan span) => new("=", [left, right], span);

    private VariableTerm NewVariable(SourceSpan span) => new($"{VariablePrefix}{_next++}", span);

    private void Report(SyntaxTerm term, string message) =>
        _diagnostics.Add(
            new Diagnostic(CompilerDiagnosticIds.InvalidGrammarRule, DiagnosticSeverity.Error, message, term.Span, _fileName)
        );
}
