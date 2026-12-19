using System.Buffers;
using System.Collections;
using System.Runtime.CompilerServices;
using DotProlog.Runtime;

namespace DotProlog.Syntax;

/// <summary>
/// Reads Prolog source into <see cref="SyntaxTerm"/>s using an operator-precedence parser driven by
/// an <see cref="OperatorTable"/>. Errors are reported as diagnostics; the reader recovers by
/// skipping to the next clause terminator so a single bad clause does not hide the rest of the file.
/// </summary>
public sealed class TermReader
{
    /// <summary>Maximum priority of a whole term.</summary>
    private const int MaxTermPriority = 1200;

    /// <summary>Maximum priority of an argument or list element; <c>,</c> separates instead of operating.</summary>
    private const int ArgumentPriority = 999;

    /// <summary>Maximum number of nested parser calls accepted by the reader.</summary>
    public const int MaxNestingDepth = 512;

    /// <summary>
    /// Maximum resulting term depth. A list, a sequence of goals, a chain of alternatives, and
    /// quoted text continue their level rather than nesting, so they may be of any length.
    /// </summary>
    public const int MaxTermDepth = 512;

    private int _nestingDepth;
    private bool _hasStringTerm;
    private readonly Lexer _lexer;
    private readonly OperatorTable _operators;
    private readonly List<Diagnostic> _diagnostics;
    private readonly string? _fileName;
    private readonly CharacterConversionTable? _conversions;
    private readonly PrologFlags? _flags;
    private Token _current;
    private Token? _lookahead;
    private Token? _secondLookahead;

    private TermReader(
        string text,
        string? fileName,
        OperatorTable operators,
        List<Diagnostic> diagnostics,
        CharacterConversionTable? conversions,
        PrologFlags? flags,
        bool allowEndAtEof = false
    )
    {
        _fileName = fileName;
        _operators = operators;
        _diagnostics = diagnostics;
        _conversions = conversions;
        _flags = flags;
        _lexer = new Lexer(text, fileName, diagnostics, conversions, flags, allowEndAtEof) { Operators = operators };
        _current = ReadToken();
    }

    /// <summary>Reads every clause and directive in <paramref name="text"/>.</summary>
    /// <param name="text">Prolog source.</param>
    /// <param name="fileName">File name used in diagnostics, when known.</param>
    /// <param name="operators">Operator table to read with; a default ISO table is used when omitted.</param>
    /// <param name="characterConversions">Program-owned input-character mappings, when applicable.</param>
    /// <param name="flags">Program-owned flags controlling whether character conversion is active.</param>
    /// <param name="directiveExpansion">
    /// Optional source-level directive expander. A non-null result replaces the directive with the
    /// returned clauses before the next clause is lexed. This is the seam used by ISO
    /// <c>include/1</c>, whose included operator and character-conversion declarations must affect
    /// the remainder of the including source.
    /// </param>
    /// <param name="clauseBoundary">
    /// Optional state transition run after a clause is parsed and before its reader directives or
    /// the first token of the next clause. ISO module interfaces and bodies use this seam.
    /// </param>
    /// <param name="readerDirectiveApplied">Optional state transition after reader directives and before lexing resumes.</param>
    public static ParseResult ReadProgram(
        string text,
        string? fileName = null,
        OperatorTable? operators = null,
        CharacterConversionTable? characterConversions = null,
        PrologFlags? flags = null,
        Func<SyntaxTerm, ParseResult?>? directiveExpansion = null,
        Action<SyntaxTerm>? clauseBoundary = null,
        Action<SyntaxTerm>? readerDirectiveApplied = null
    ) =>
        ReadProgramCore(
            text,
            fileName,
            operators,
            characterConversions,
            flags,
            directiveExpansion,
            clauseBoundary is null ? null : IgnoreStringFlag(clauseBoundary),
            readerDirectiveApplied
        );

    private static Action<SyntaxTerm, bool> IgnoreStringFlag(Action<SyntaxTerm> boundary) => (clause, _) => boundary(clause);

    internal static ParseResult ReadProgramCore(
        string text,
        string? fileName,
        OperatorTable? operators,
        CharacterConversionTable? characterConversions,
        PrologFlags? flags,
        Func<SyntaxTerm, ParseResult?>? directiveExpansion,
        Action<SyntaxTerm, bool>? clauseBoundary,
        Action<SyntaxTerm>? readerDirectiveApplied
    )
    {
        ArgumentNullException.ThrowIfNull(text);

        List<Diagnostic> diagnostics = [];
        var reader = new TermReader(
            text,
            fileName,
            operators ?? new OperatorTable(includeExtensions: flags?.IsoReading != true),
            diagnostics,
            characterConversions,
            flags
        );
        LocalClauses local = default;
        using var clauses = new PendingItems<SyntaxTerm>(local, splitFirstLargeBlock: true);

        while (reader._current.Kind != TokenKind.Eof)
        {
            var clause = reader.ReadClause(out _, splitRule: false);
            if (clause is not null)
            {
                // Reader-state and source-expansion directives take effect while the full stop is
                // still current, before Advance lexes the first token of the following clause.
                clauseBoundary?.Invoke(clause, reader._hasStringTerm);
                reader.ApplyCharacterConversionDirective(clause);
                reader.ApplyOperatorDirective(clause);
                readerDirectiveApplied?.Invoke(clause);

                var expanded = directiveExpansion?.Invoke(clause);
                if (expanded is null)
                {
                    clauses.Push(clause);
                }
                else
                {
                    for (var i = 0; i < expanded.Clauses.Count; i++)
                        clauses.Push(expanded.Clauses[i]);
                    diagnostics.AddRange(expanded.Diagnostics);
                }

                reader.Advance();
            }
        }

        return new ParseResult(clauses.DrainToArray(), diagnostics);
    }

    /// <summary>
    /// Reads <paramref name="text"/> as <c>number_chars/2</c> and <c>number_codes/2</c> read their
    /// list (ISO 8.16.7 and 8.16.8): layout text, which may hold comments, then an optional <c>-</c>
    /// name token, then one number token, and nothing after it, not even layout. So <c>" 1"</c>,
    /// <c>"-1"</c>, and <c>"/**/1"</c> are numbers, and <c>"1 "</c> and <c>"+1"</c> are not. In both
    /// modes a quoted <c>'-'</c> and one before layout or a comment form a negative number, so
    /// <c>"- 1"</c> and <c>"'-'1"</c> are numbers.
    /// </summary>
    /// <remarks>
    /// The runtime reads these lists with its own <c>NumberReader</c>, since it cannot depend on this
    /// assembly. This is the reader's view of the same text, built from the lexer itself, and the
    /// tests hold the two to the same answers.
    /// </remarks>
    /// <param name="text">The characters of the list.</param>
    /// <param name="flags">Program-owned flags; character conversion does not apply here.</param>
    /// <param name="diagnostics">Why the text is not a number, when it is not.</param>
    /// <returns>
    /// An <see cref="IntegerTerm"/>, <see cref="BigIntegerTerm"/>, <see cref="RationalTerm"/>, or
    /// <see cref="FloatTerm"/>; or <see langword="null"/> when the text is not a number or is a float
    /// beyond the finite range, which a <see cref="DiagnosticIds.FloatOverflow"/> diagnostic reports.
    /// </returns>
    internal static SyntaxTerm? ReadNumber(string text, PrologFlags? flags, out IReadOnlyList<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(text);

        List<Diagnostic> found = [];
        diagnostics = found;
        var lexer = new Lexer(text, null, found, conversions: null, flags);

        var token = lexer.Next();
        var start = token.Span;

        // A minus name token forms a negative number in both modes, quoted or before layout too.
        var negate = token is { Kind: TokenKind.Atom, Text: "-" };
        if (negate)
        {
            token = lexer.Next();
        }

        var end = lexer.Next();
        if (token.Kind is not (TokenKind.Integer or TokenKind.Float) || end.Kind != TokenKind.Eof || end.PrecededByLayout)
        {
            found.Add(new Diagnostic(DiagnosticIds.InvalidNumber, DiagnosticSeverity.Error, "The text is not a number.", start));
            return null;
        }

        if (found.Count > 0)
        {
            return null;
        }

        var span = start.To(token.Span);
        if (token.Kind == TokenKind.Integer)
        {
            return IntegerLiteral(token, negate, span);
        }

        if (token.FloatOverflow)
        {
            found.Add(FloatOverflowDiagnostic(token, negate, span, null));
            return null;
        }

        return new FloatTerm(negate ? -token.Float : token.Float, span);
    }

    /// <summary>Reads a single term, which may but need not be followed by a clause terminator.</summary>
    /// <param name="text">Prolog source.</param>
    /// <param name="fileName">File name used in diagnostics, when known.</param>
    /// <param name="operators">Operator table to read with; a default ISO table is used when omitted.</param>
    /// <param name="characterConversions">Program-owned input-character mappings, when applicable.</param>
    /// <param name="flags">Program-owned flags controlling whether character conversion is active.</param>
    public static ParseResult ReadTerm(
        string text,
        string? fileName = null,
        OperatorTable? operators = null,
        CharacterConversionTable? characterConversions = null,
        PrologFlags? flags = null
    )
    {
        ArgumentNullException.ThrowIfNull(text);

        List<Diagnostic> diagnostics = [];
        var reader = new TermReader(
            text,
            fileName,
            operators ?? new OperatorTable(includeExtensions: flags?.IsoReading != true),
            diagnostics,
            characterConversions,
            flags,
            allowEndAtEof: true
        );
        var term = reader.ParseTerm(MaxTermPriority, out _);
        if (term is not null && !reader.ValidateDepth(term))
        {
            term = null;
        }
        if (term is not null && reader._current.Kind == TokenKind.End)
        {
            reader.Advance();
        }

        if (term is not null && reader._current.Kind != TokenKind.Eof)
        {
            reader.Report(
                DiagnosticIds.UnexpectedToken,
                $"Expected end of input after the term but found {Describe(reader._current)}.",
                reader._current.Span
            );
        }

        return new ParseResult(term is null ? [] : [term], diagnostics);
    }

    /// <summary>
    /// Applies <c>:- op(Priority, Type, Name)</c> to the table being read with.
    /// </summary>
    /// <remarks>
    /// The directive is still returned and still runs as a goal when the unit is loaded, which is
    /// what keeps the run-time table in step when a program is read once and loaded into an engine
    /// whose table is a different instance. Applying it twice is harmless: it sets the same entry.
    /// </remarks>
    private void ApplyOperatorDirective(SyntaxTerm clause)
    {
        if (
            clause is not CompoundTerm { Name: ":-", Arity: 1 } directive
            || directive.Arguments[0] is not CompoundTerm { Name: "op", Arity: 3 } declaration
            || declaration.Arguments[0] is not IntegerTerm priority
            || declaration.Arguments[1] is not AtomTerm type
            || priority.Value is < 0 or > 1200
        )
        {
            return;
        }

        OperatorType? specifier = type.Name switch
        {
            "xfx" => OperatorType.Xfx,
            "xfy" => OperatorType.Xfy,
            "yfx" => OperatorType.Yfx,
            "fy" => OperatorType.Fy,
            "fx" => OperatorType.Fx,
            "xf" => OperatorType.Xf,
            "yf" => OperatorType.Yf,
            _ => null,
        };

        if (specifier is null)
        {
            return;
        }

        // A malformed declaration is left alone here and reported when it runs as a goal. Validate
        // the whole name list before changing the reader table so directives are atomic too.
        SyntaxTerm[] names = [.. NamesOf(declaration.Arguments[2])];
        if (
            names.Any(name =>
                name is not AtomTerm atom
                || _operators.DefinitionConflict((int)priority.Value, specifier.Value, atom.Name)
                    != OperatorDefinitionConflict.None
            )
        )
        {
            return;
        }

        foreach (var atom in names.Cast<AtomTerm>())
        {
            _operators.Define((int)priority.Value, specifier.Value, atom.Name);
        }
    }

    /// <summary>The names of an <c>op/3</c> declaration, which may be one atom or a list of them.</summary>
    private static IEnumerable<SyntaxTerm> NamesOf(SyntaxTerm names)
    {
        var current = names;

        while (current is CompoundTerm { Name: ".", Arity: 2 } cons)
        {
            yield return cons.Arguments[0];
            current = cons.Arguments[1];
        }

        if (current is not AtomTerm { Name: "[]" })
        {
            yield return current;
        }
    }

    // Only the bundled libraries can discard the outer rule node. The
    // caller discards the whole first pass if any clause needs normal loading.
    internal static bool TryReadBundledClauses(string text, string name, Func<SyntaxTerm, SyntaxTerm?, bool, bool> collect)
    {
        List<Diagnostic> diagnostics = [];
        var reader = new TermReader(text, name, new OperatorTable(), diagnostics, null, null);
        while (reader._current.Kind != TokenKind.Eof)
        {
            var head = reader.ReadClause(out var body, splitRule: true);
            if (head is null || diagnostics.Count != 0 || !collect(head, body, reader._hasStringTerm))
                return false;
            reader.Advance();
        }
        return diagnostics.Count == 0;
    }

    private SyntaxTerm? ReadClause(out SyntaxTerm? body, bool splitRule)
    {
        _hasStringTerm = false;
        var term = ParseTerm(MaxTermPriority, out _, null, out body, splitRule);

        if (term is null || !ValidateDepth(term, body))
        {
            SkipToClauseEnd();
            return null;
        }

        if (_current.Kind != TokenKind.End)
        {
            Report(
                DiagnosticIds.MissingEndToken,
                $"Expected '.' to end the clause but found {Describe(_current)}.",
                _current.Span
            );
            SkipToClauseEnd();
            return null;
        }

        return term;
    }

    /// <summary>
    /// Applies reader-state directives before the first token of the next clause is lexed.
    /// </summary>
    private void ApplyCharacterConversionDirective(SyntaxTerm clause)
    {
        if (clause is not CompoundTerm { Name: ":-", Arity: 1 } directive)
        {
            return;
        }

        var goal = directive.Arguments[0];
        if (
            _conversions is not null
            && goal is CompoundTerm { Name: "char_conversion", Arity: 2, Arguments: [AtomTerm input, AtomTerm output] }
            && IsCharacter(input)
            && IsCharacter(output)
        )
        {
            _conversions.Set(CodeOf(input.Name), CodeOf(output.Name));
            return;
        }

        if (
            _flags is not null
            && goal
                is CompoundTerm
                {
                    Name: "set_prolog_flag",
                    Arity: 2,
                    Arguments: [AtomTerm { Name: "char_conversion" }, AtomTerm value],
                }
            && value.Name is "on" or "off"
        )
        {
            _flags.SetCharConversion(value.Name == "on");
        }
    }

    /// <summary>Whether an atom is one Unicode code point in the program's character model.</summary>
    private bool IsCharacter(AtomTerm atom) =>
        atom.Name.Length == 1
        || ((_flags?.CodePointCharacters ?? true) && atom.Name.Length == 2 && CodePointText.IsPairAt(atom.Name, 0));

    private static int CodeOf(string character) =>
        character.Length == 2 ? char.ConvertToUtf32(character[0], character[1]) : character[0];

    private void SkipToClauseEnd()
    {
        while (_current.Kind is not (TokenKind.End or TokenKind.Eof))
        {
            Advance();
        }

        if (_current.Kind == TokenKind.End)
        {
            Advance();
        }
    }

    /// <summary>
    /// Reads one term. An operand read with <paramref name="stopBefore"/> ends at that infix
    /// operator instead of consuming it, which is how the loop that reads a right-associative
    /// chain collects its operands without a nested call per link.
    /// </summary>
    private SyntaxTerm? ParseTerm(int maxPriority, out int priority, string? stopBefore = null) =>
        ParseTerm(maxPriority, out priority, stopBefore, out _, splitRule: false);

    private SyntaxTerm? ParseTerm(int maxPriority, out int priority, string? stopBefore, out SyntaxTerm? body, bool splitRule)
    {
        priority = 0;
        if (_nestingDepth >= MaxNestingDepth || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            body = null;
            ReportDepth(_current.Span, MaxNestingDepth);
            return null;
        }

        _nestingDepth++;
        try
        {
            return ParseTermCore(maxPriority, out priority, stopBefore, out body, splitRule);
        }
        finally
        {
            _nestingDepth--;
        }
    }

    // The parser builds lists and operator chains iteratively, so only their consumers could
    // recurse on them. The compiler follows a list, a sequence of goals, and a chain of
    // alternatives link by link, and quoted text becomes such a list, so none of those costs
    // depth. Every other argument is one nesting level, which bounds an operator chain and a
    // condition nested in another.
    private bool ValidateDepth(SyntaxTerm term, SyntaxTerm? body = null)
    {
        if (body is null && term is not CompoundTerm)
            return true;

        SyntaxTerm? violation = null;
        LocalItems<(SyntaxTerm Term, int Depth)> local = default;
        using var pending = new PendingItems<(SyntaxTerm Term, int Depth)>(local);
        // A split rule still charges one level for the omitted :-/2 node.
        if (body is not null)
            pending.Push((body, 2));
        pending.Push((term, body is null ? 1 : 2));
        while (pending.TryPop(out var entry))
        {
            if (entry.Depth > MaxTermDepth)
            {
                // Preserve the rightmost diagnostic of the old tail-first walk.
                // A subtree contributes only its first over-budget node.
                violation = entry.Term;
                continue;
            }

            if (entry.Term is CompoundTerm compound)
            {
                var last = compound.Arguments.Count - 1;
                // Visit the head first so the stack does not grow with the
                // length of a list, conjunction or sequence of alternatives.
                for (var i = last; i >= 0; i--)
                {
                    var continues = i == last && compound is { Name: "." or "," or ";", Arity: 2 };
                    var depth = continues ? entry.Depth : entry.Depth + 1;
                    var child = compound.Arguments[i];
                    if (child is CompoundTerm || depth > MaxTermDepth)
                        pending.Push((child, depth));
                }
            }
        }

        if (violation is null)
            return true;
        ReportDepth(violation.Span, MaxTermDepth);
        return false;
    }

    private void ReportDepth(SourceSpan span, int limit) =>
        Report(
            DiagnosticIds.NestingLimitExceeded,
            $"Source term exceeds the available reader depth budget (maximum {limit}).",
            span
        );

    // Store both references directly for binary compounds, operators and list cells.
    private sealed class BinaryArguments(SyntaxTerm first, SyntaxTerm second) : IReadOnlyList<SyntaxTerm>, ICollection<SyntaxTerm>
    {
        public int Count => 2;

        public SyntaxTerm this[int index] =>
            index switch
            {
                0 => first,
                1 => second,
                _ => throw new ArgumentOutOfRangeException(nameof(index)),
            };

        public IEnumerator<SyntaxTerm> GetEnumerator()
        {
            yield return first;
            yield return second;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        // AddRange and ToArray use ICollection.CopyTo to avoid allocating
        // an enumerator when the compiler copies a pair into its work list.
        void ICollection<SyntaxTerm>.CopyTo(SyntaxTerm[] array, int arrayIndex)
        {
            ArgumentNullException.ThrowIfNull(array);
            ArgumentOutOfRangeException.ThrowIfNegative(arrayIndex);
            if (array.Length - arrayIndex < Count)
                throw new ArgumentException("The destination must have room for both arguments.", nameof(array));
            array[arrayIndex] = first;
            array[arrayIndex + 1] = second;
        }

        bool ICollection<SyntaxTerm>.Contains(SyntaxTerm item) => first == item || second == item;

        bool ICollection<SyntaxTerm>.IsReadOnly => true;

        void ICollection<SyntaxTerm>.Add(SyntaxTerm item) => throw new NotSupportedException();

        bool ICollection<SyntaxTerm>.Remove(SyntaxTerm item) => throw new NotSupportedException();

        void ICollection<SyntaxTerm>.Clear() => throw new NotSupportedException();
    }

    private static CompoundTerm BinaryOperator(string name, SourceSpan span, SyntaxTerm left, SyntaxTerm right) =>
        new(name, new BinaryArguments(left, right), left.Span.To(right.Span)) { NameSpan = span };

    // Reserve more space once per source without increasing the local
    // capacity of every nested list or operator chain.
    [InlineArray(32)]
    private struct LocalClauses
    {
        private SyntaxTerm _first;
    }

    [InlineArray(4)]
    private struct LocalItems<T>
    {
        private T _first;
    }

    // Keep full blocks in place as the stack grows. Clauses and list
    // elements can use the same stack type even during a nested read.
    private ref struct PendingItems<T>(Span<T> local, bool splitFirstLargeBlock = false)
    {
        // Cover the first 16 + 64 pooled entries in one allocation.
        private const int FirstBlockSize = 80;

        // Only the first block stays with the thread. A nested sequence
        // must not borrow a buffer still holding its parent's operands.
        [ThreadStatic]
        private static T[]? s_firstBlock;

        [ThreadStatic]
        private static bool s_inUse;

        // Cache one empty stack per thread and item type. Bound its
        // backing array so an unusually long input cannot retain a large one.
        private const int MaxCachedBlocks = 32;

        [ThreadStatic]
        private static Stack<T[]>? s_spareStack;

        private readonly Span<T> _local = local;
        private Stack<T[]>? _full;
        private T[]? _block;
        private int _count;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Push(T item)
        {
            var block = _block;
            if (block is null && _count < _local.Length)
            {
                _local[_count++] = item;
                return;
            }

            if (block is null || _count == block.Length)
                block = NextBlock();
            block[_count++] = item;
        }

        private static Stack<T[]> RentStack()
        {
            // A nested read must not see its parent's full blocks.
            var stack = s_spareStack;
            s_spareStack = null;
            return stack ?? new Stack<T[]>(8);
        }

        private T[] NextBlock()
        {
            if (_block is not null)
            {
                // A medium-sized program may need only half of the first
                // large block. Keep subsequent blocks large for long inputs.
                var size = _full switch
                {
                    null => 256,
                    { Count: 1 or 2 } when splitFirstLargeBlock => 512,
                    _ => 1024,
                };
                var next = ArrayPool<T>.Shared.Rent(size);
                (_full ??= RentStack()).Push(_block);
                _block = next;
            }
            else if (s_inUse)
            {
                _block = ArrayPool<T>.Shared.Rent(FirstBlockSize);
            }
            else
            {
                _block = s_firstBlock ??= new T[FirstBlockSize];
                s_inUse = true;
            }
            _count = 0;
            return _block;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool TryPop(out T item)
        {
            if (_count == 0)
            {
                if (_block is null)
                {
                    item = default!;
                    return false;
                }
                ReleaseBlock(_block);
            }
            _count--;
            item = _block is null ? _local[_count] : _block[_count];
            return true;
        }

        // The parse result owns its array. Copy the newest block to the end
        // so clauses keep their source order as we release the stack.
        internal T[] DrainToArray()
        {
            var remaining = _block is null ? _count : _local.Length + _count;
            if (_full is not null)
            {
                foreach (var full in _full)
                    remaining = checked(remaining + full.Length);
            }

            T[] result = remaining == 0 ? [] : new T[remaining];
            while (_block is { } block)
            {
                remaining -= _count;
                block.AsSpan(0, _count).CopyTo(result.AsSpan(remaining));
                ReleaseBlock(block);
            }
            _local[.._count].CopyTo(result);
            _count = 0;
            return result;
        }

        private void ReleaseBlock(T[] block)
        {
            if (ReferenceEquals(block, s_firstBlock))
            {
                Array.Clear(block);
                s_inUse = false;
            }
            else
            {
                ArrayPool<T>.Shared.Return(block, clearArray: true);
            }
            _block = _full?.TryPop(out var previous) == true ? previous : null;
            _count = _block?.Length ?? _local.Length;
        }

        public void Dispose()
        {
            while (_block is { } block)
                ReleaseBlock(block);
            if (_full is { Capacity: <= MaxCachedBlocks })
            {
                s_spareStack = _full;
                _full = null;
            }
        }
    }

    private SyntaxTerm? ParseTermCore(int maxPriority, out int priority, string? stopBefore, out SyntaxTerm? body, bool splitRule)
    {
        body = null;
        var left = ParsePrimary(maxPriority, out priority);
        if (left is null)
        {
            return null;
        }

        while (true)
        {
            var name = InfixName(_current);
            if (name is null || !_operators.TryGetReadableInfixOrPostfix(name, IsoReading, out var op))
            {
                return left;
            }

            if (name == stopBefore || op.Priority > maxPriority || priority > op.LeftPriority)
            {
                return left;
            }

            var operatorSpan = _current.Span;
            Advance();

            if (op.IsPostfix)
            {
                left = new CompoundTerm(name, [left], left.Span.To(operatorSpan)) { NameSpan = operatorSpan };
                priority = op.Priority;
                continue;
            }

            // The right operand of a right-associative operator continues the same chain. Each
            // operand stops at the chain's operator and the chain is built from its end, so a
            // sequence of goals or a chain of alternatives of any length costs one nesting level.
            if (op.Type == OperatorType.Xfy)
            {
                var operand = ParseTerm(op.RightPriority, out var operandPriority, name);
                if (operand is null || !FitsOperand(operand, operandPriority, op.RightPriority))
                {
                    return null;
                }

                // Keep the chain buffer off the stack for ordinary expressions.
                if (Continues(name, op, operandPriority, out var chainSpan))
                {
                    operand = ParseChain(name, op, operand, chainSpan);
                    if (operand is null)
                        return null;
                }

                left = BinaryOperator(name, operatorSpan, left, operand);
                priority = op.Priority;
                continue;
            }

            var right = ParseTerm(op.RightPriority, out var rightPriority);
            if (right is null || !FitsOperand(right, rightPriority, op.RightPriority))
            {
                return null;
            }

            if (splitRule && name == ":-" && _current.Kind == TokenKind.End)
            {
                body = right;
                return left;
            }

            left = BinaryOperator(name, operatorSpan, left, right);
            priority = op.Priority;
        }
    }

    private SyntaxTerm? ParseChain(string name, PrologOperator op, SyntaxTerm operand, SourceSpan chainSpan)
    {
        // Each pending left operand owns the operator immediately following it.
        LocalItems<(SyntaxTerm Left, SourceSpan Operator)> local = default;
        using var links = new PendingItems<(SyntaxTerm Left, SourceSpan Operator)>(local);
        int priority;
        do
        {
            links.Push((operand, chainSpan));
            Advance();
            var next = ParseTerm(op.RightPriority, out priority, name);
            if (next is null || !FitsOperand(next, priority, op.RightPriority))
                return null;
            operand = next;
        } while (Continues(name, op, priority, out chainSpan));

        while (links.TryPop(out var link))
            operand = BinaryOperator(name, link.Operator, link.Left, operand);
        return operand;
    }

    /// <summary>
    /// Whether the next token is the operator of the chain being read, so the term just read is
    /// followed by another operand of the same chain.
    /// </summary>
    private bool Continues(string name, PrologOperator op, int priority, out SourceSpan span)
    {
        span = _current.Span;
        return InfixName(_current) == name && priority <= op.LeftPriority;
    }

    private string? InfixName(Token token)
    {
        if (token.Kind == TokenKind.Atom)
        {
            return token.BackQuoted && IsoReading ? null : token.Text;
        }

        return token.IsPunctuation(",") || token.IsPunctuation("|") ? token.Text : null;
    }

    private SyntaxTerm? ParsePrimary(int maxPriority, out int priority)
    {
        priority = 0;
        var token = _current;

        switch (token.Kind)
        {
            case TokenKind.Integer:
                Advance();
                return IntegerLiteral(token, negate: false, token.Span);

            case TokenKind.Float:
                Advance();
                return FloatLiteral(token, negate: false, token.Span);

            case TokenKind.String:
                // Count only literals consumed by this clause. Lookahead can
                // read ahead, and atom-valued quotes are already atoms here.
                _hasStringTerm = true;
                Advance();
                return new StringTerm(token.Text, token.Span);

            case TokenKind.Variable:
                Advance();
                return new VariableTerm(token.Text, token.Span);

            // ISO lexes a back-quoted string but gives it no meaning as a term (6.4.7).
            case TokenKind.Atom when token.BackQuoted && IsoReading:
                Report(DiagnosticIds.UnexpectedToken, "A back-quoted string is not a term in ISO Prolog.", token.Span);
                return null;

            case TokenKind.Atom:
                return ParseAtomOrOperator(maxPriority, out priority);

            case TokenKind.Punctuation when token.Text == "(":
            {
                Advance();
                var inner = ParseTerm(MaxTermPriority, out _);
                return inner is null || !Expect(")") ? null : inner;
            }

            case TokenKind.Punctuation when token.Text == "[":
                return ParseList();

            case TokenKind.Punctuation when token.Text == "{":
            {
                Advance();
                if (_current.IsPunctuation("}"))
                {
                    var braceSpan = token.Span.To(_current.Span);
                    Advance();
                    if (_current.OpensArgumentList)
                    {
                        Advance();
                        return ParseArguments("{}", braceSpan);
                    }

                    return new AtomTerm("{}", braceSpan);
                }

                var inner = ParseTerm(MaxTermPriority, out _);
                if (inner is null)
                {
                    return null;
                }

                var span = token.Span.To(_current.Span);
                return Expect("}") ? new CompoundTerm("{}", [inner], span) { NameSpan = token.Span } : null;
            }

            default:
                Report(DiagnosticIds.UnexpectedToken, $"Expected a term but found {Describe(token)}.", token.Span);
                return null;
        }
    }

    private SyntaxTerm? ParseAtomOrOperator(int maxPriority, out int priority)
    {
        priority = 0;
        var token = _current;
        var name = token.Text;

        // 'foo(' with no intervening layout is a compound term; 'foo (' is not.
        var next = Peek();
        if (next.OpensArgumentList)
        {
            Advance();
            Advance();
            return ParseArguments(name, token.Span);
        }

        if (
            IsoReading
            && token.DoubleQuoted
            && name == "-"
            && next.Kind is TokenKind.Integer or TokenKind.Float
            && !next.PrecededByLayout
        )
        {
            Report(DiagnosticIds.UnexpectedToken, "A numeric literal cannot immediately follow a double-quoted atom.", next.Span);
            return null;
        }

        // A minus name before a numeric literal is part of the literal, not a prefix operator, in
        // both modes: quoted and before layout too. A double-quoted "-" is no name token, and a plus
        // never is (Cor.2): +1 is +(1).
        if (name == "-" && next.Kind is TokenKind.Integer or TokenKind.Float && !token.DoubleQuoted)
        {
            Advance();
            var literal = _current;
            Advance();
            var span = token.Span.To(literal.Span);
            return literal.Kind == TokenKind.Integer
                ? IntegerLiteral(literal, negate: true, span)
                : FloatLiteral(literal, negate: true, span);
        }

        if (_operators.TryGetPrefix(name, out var prefix))
        {
            if (prefix.Priority <= maxPriority && CanStartTerm(next))
            {
                Advance();
                var operand = ParseTerm(prefix.RightPriority, out var operandPriority);
                if (operand is null || !FitsOperand(operand, operandPriority, prefix.RightPriority))
                {
                    return null;
                }

                priority = prefix.Priority;
                return new CompoundTerm(name, [operand], token.Span.To(operand.Span)) { NameSpan = token.Span };
            }

            // In X = \+ ;(a,b), the adjacent '(' makes ';' the functor of the operand.
            // Falling back to a bare '\+' would silently turn the term into a disjunction.
            if (
                prefix.Priority > maxPriority
                && next.Kind == TokenKind.Atom
                && _operators.TryGetReadableInfixOrPostfix(next.Text, IsoReading, out _)
                && PeekAfterNext().OpensArgumentList
            )
            {
                Report(
                    DiagnosticIds.OperatorPriorityClash,
                    $"The prefix expression starting with '{name}' needs brackets here.",
                    token.Span
                );
                return null;
            }
        }

        Advance();

        // ISO gives an atom that is an operator priority 1201, so it stands bare only where a whole
        // term, an argument, or a list element does (6.3.1.3); SWI-Prolog uses its own priority.
        // Reuse the prefix lookup above. Missing definitions have priority zero.
        _operators.TryGetInfixOrPostfix(name, out var other);
        priority = Math.Max(prefix.Priority, other.Priority);
        if (IsoReading && priority > 0)
        {
            priority = MaxTermPriority + 1;
        }

        return new AtomTerm(name, token.Span);
    }

    private bool IsoReading => _flags?.IsoReading ?? false;

    /// <summary>
    /// Whether an operand's priority is within its operator's limit, as ISO reading requires. Only an
    /// atom that is an operator, which ISO reads bare with priority 1201, can exceed it.
    /// </summary>
    private bool FitsOperand(SyntaxTerm operand, int priority, int limit)
    {
        if (!IsoReading || priority <= limit)
        {
            return true;
        }

        var name = operand is AtomTerm atom ? atom.Name : string.Empty;
        Report(DiagnosticIds.OperatorPriorityClash, $"The operator '{name}' needs brackets to be an operand.", operand.Span);
        return false;
    }

    private static SyntaxTerm IntegerLiteral(Token token, bool negate, SourceSpan span)
    {
        if (!token.RationalDenominator.IsZero)
        {
            return new RationalTerm(negate ? -token.Big : token.Big, token.RationalDenominator, span);
        }

        if (token.IntegerOverflow)
        {
            // Integers are unbounded; a literal past the long range keeps its exact value.
            return new BigIntegerTerm(negate ? -token.Big : token.Big, span);
        }

        return new IntegerTerm(negate ? -token.Integer : token.Integer, span);
    }

    private static Diagnostic FloatOverflowDiagnostic(Token token, bool negate, SourceSpan span, string? fileName) =>
        new Diagnostic(
            DiagnosticIds.FloatOverflow,
            DiagnosticSeverity.Error,
            $"Floating-point literal '{(negate ? "-" : string.Empty)}{token.Text}' exceeds the finite range.",
            span,
            fileName
        )
        {
            RepresentationLimit = negate ? "min_float" : "max_float",
        };

    private FloatTerm FloatLiteral(Token token, bool negate, SourceSpan span)
    {
        if (token.FloatOverflow)
        {
            _diagnostics.Add(FloatOverflowDiagnostic(token, negate, span, _fileName));
        }

        return new FloatTerm(negate ? -token.Float : token.Float, span);
    }

    private bool CanStartTerm(Token token)
    {
        if (token.Kind is TokenKind.End or TokenKind.Eof)
        {
            return false;
        }

        if (token.Kind == TokenKind.Punctuation)
        {
            return token.Text is "(" or "[" or "{";
        }

        // An infix or postfix name without a prefix definition can start a compound
        // in functional notation, as in - mod(a,b). Layout before '(' rules that out.
        if (
            token.Kind == TokenKind.Atom
            && _operators.TryGetReadableInfixOrPostfix(token.Text, IsoReading, out _)
            && !_operators.TryGetPrefix(token.Text, out _)
        )
        {
            return PeekAfterNext().OpensArgumentList;
        }

        return true;
    }

    private CompoundTerm? ParseArguments(string name, SourceSpan nameSpan)
    {
        // Keep only the arguments followed by a comma. The last argument
        // can go straight into the result for arities one through four.
        SyntaxTerm? first = null;
        SyntaxTerm? second = null;
        SyntaxTerm? third = null;
        List<SyntaxTerm>? arguments = null;
        var count = 0;
        SyntaxTerm? argument;
        while (true)
        {
            argument = ParseTerm(ArgumentPriority, out _);
            if (argument is null)
            {
                return null;
            }
            if (!_current.IsPunctuation(","))
                break;

            switch (count++)
            {
                case 0:
                    first = argument;
                    break;
                case 1:
                    second = argument;
                    break;
                case 2:
                    third = argument;
                    break;
                default:
                    arguments ??= new List<SyntaxTerm>(8) { first!, second!, third! };
                    arguments.Add(argument);
                    break;
            }
            Advance();
        }

        var span = nameSpan.To(_current.Span);
        if (!Expect(")"))
        {
            return null;
        }

        arguments?.Add(argument);
        IReadOnlyList<SyntaxTerm> parsedArguments = count switch
        {
            0 => [argument],
            1 => new BinaryArguments(first!, argument),
            2 => new[] { first!, second!, argument },
            3 => new[] { first!, second!, third!, argument },
            _ => arguments!,
        };
        return new CompoundTerm(name, parsedArguments, span) { NameSpan = nameSpan };
    }

    private SyntaxTerm? ParseList()
    {
        var openSpan = _current.Span;
        Advance();

        // '[]' is lexed as a single atom, so a ']' here means the source wrote '[ ]', which is the
        // same name: directly followed by '(' it is a functor, as in '[ ](X)'.
        if (_current.IsPunctuation("]"))
        {
            var emptySpan = openSpan.To(_current.Span);
            var next = Peek();
            Advance();
            if (next.OpensArgumentList)
            {
                Advance();
                return ParseArguments("[]", emptySpan);
            }

            return new AtomTerm("[]", emptySpan);
        }

        LocalItems<SyntaxTerm> local = default;
        using var elements = new PendingItems<SyntaxTerm>(local);
        SyntaxTerm? tail = null;

        while (true)
        {
            var element = ParseTerm(ArgumentPriority, out _);
            if (element is null)
            {
                return null;
            }

            elements.Push(element);

            if (_current.IsPunctuation(","))
            {
                Advance();
                continue;
            }

            if (_current.IsPunctuation("|"))
            {
                Advance();
                var rest = ParseTerm(ArgumentPriority, out _);
                if (rest is null)
                {
                    return null;
                }

                tail = rest;
            }

            break;
        }

        var listSpan = openSpan.To(_current.Span);
        if (!Expect("]"))
        {
            return null;
        }

        var result = tail ?? new AtomTerm("[]", openSpan);
        while (elements.TryPop(out var head))
        {
            result = new CompoundTerm(ListFunctor, new BinaryArguments(head, result), listSpan);
        }

        return result;
    }

    /// <summary>The ISO list constructor. Lists are right-nested <c>'.'(Head, Tail)</c> terms ending in <c>[]</c>.</summary>
    public const string ListFunctor = ".";

    /// <summary>The ISO empty list atom.</summary>
    public const string EmptyListAtom = "[]";

    private bool Expect(string punctuation)
    {
        if (_current.IsPunctuation(punctuation))
        {
            Advance();
            return true;
        }

        Report(DiagnosticIds.UnexpectedToken, $"Expected '{punctuation}' but found {Describe(_current)}.", _current.Span);
        return false;
    }

    private static string Describe(Token token) =>
        token.Kind switch
        {
            TokenKind.Eof => "end of file",
            TokenKind.End => "'.'",
            _ => $"'{token.Text}'",
        };

    private Token Peek()
    {
        _lookahead ??= ReadToken();
        return _lookahead.Value;
    }

    private Token PeekAfterNext()
    {
        _secondLookahead ??= ReadToken();
        return _secondLookahead.Value;
    }

    private void Advance()
    {
        if (_lookahead is { } pending)
        {
            _current = pending;
            _lookahead = _secondLookahead;
            _secondLookahead = null;
            return;
        }

        _current = ReadToken();
    }

    private Token ReadToken()
    {
        var token = _lexer.Next();
        // Atom-valued double quotes have the same grammatical role and operator priority
        // as other quoted atoms. Normalizing them after parsing is too late (Cor.1 6.3.7).
        return token.Kind == TokenKind.String && _flags?.DoubleQuotes == DoubleQuotesMode.Atom
            ? token with
            {
                Kind = TokenKind.Atom,
                Quoted = true,
                DoubleQuoted = true,
            }
            : token;
    }

    private void Report(string id, string message, SourceSpan span) =>
        _diagnostics.Add(new Diagnostic(id, DiagnosticSeverity.Error, message, span, _fileName));
}
