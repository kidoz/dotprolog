using System.Globalization;
using System.Numerics;
using System.Text;
using DotProlog.Runtime;

namespace DotProlog.Syntax;

/// <summary>
/// Turns Prolog source text into <see cref="Token"/>s. The lexer never throws on malformed input:
/// it records a <see cref="Diagnostic"/> and produces the closest reasonable token so the reader can
/// keep going and report more than one problem per file.
/// </summary>
internal sealed class Lexer
{
    private const string SymbolCharacters = "+-*/\\^<>=~:.?@#&$";

    private static readonly string[] Ascii = SingleCharacters();

    private readonly string _text;
    private readonly string? _fileName;
    private readonly List<Diagnostic> _diagnostics;
    private readonly CharacterConversionTable? _conversions;
    private readonly PrologFlags? _flags;
    private readonly bool _allowEndAtEof;
    private (string? Recent, string? Previous)[]? _spellings;
    private bool _convertCharacters;
    private int _position;
    private int _line = 1;
    private int _lineStart;

    internal OperatorTable? Operators { get; init; }

    internal Action<int, int>? CommentRead { get; init; }

    internal Lexer(
        string text,
        string? fileName,
        List<Diagnostic> diagnostics,
        CharacterConversionTable? conversions = null,
        PrologFlags? flags = null,
        bool allowEndAtEof = false
    )
    {
        _text = text;
        _fileName = fileName;
        _diagnostics = diagnostics;
        _conversions = conversions;
        _flags = flags;
        _allowEndAtEof = allowEndAtEof;
    }

    /// <summary>Reads the next token, or an <see cref="TokenKind.Eof"/> token at end of input.</summary>
    internal Token Next()
    {
        // Directives can change the table between clauses. Check it once per token.
        _convertCharacters = _flags?.CharConversion == true && _conversions is { HasMappings: true };
        var layout = false;
        int start;
        char c;
        int code;
        int width;

        // Loop rather than recurse so a long run of invalid characters cannot exhaust the stack.
        while (true)
        {
            layout |= SkipLayout();
            start = _position;

            if (_position >= _text.Length)
            {
                // EOF marks an insertion point. There is no source character left to underline.
                return new Token(TokenKind.Eof, string.Empty, SpanFrom(start) with { Length = 0 }, layout);
            }

            (code, width) = CharacterAt(_position);
            // InputAt leaves a surrogate pair's first code unit unchanged.
            c = width == 2 ? _text[_position] : AsCodeUnit(code);
            if (
                c is '_' or '\'' or '"' or '`'
                || IsAtomStart(code)
                || char.IsAsciiDigit(c)
                || IsStructural(c)
                || SymbolCharacters.Contains(c, StringComparison.Ordinal)
                || IsSolo(code)
            )
            {
                break;
            }

            Advance(width);
            var shown = width == 2 ? _text.Substring(start, 2) : c.ToString();
            Report(DiagnosticIds.UnexpectedCharacter, $"Unexpected character '{shown}'.", SpanFrom(start));
        }

        if (c is '(' or ')' or '[' or ']' or '{' or '}' or ',' or '|')
        {
            // '[]' and '{}' are atoms, not bracket pairs, when they are written adjacently.
            if ((c == '[' && Peek(1) == ']') || (c == '{' && Peek(1) == '}'))
            {
                Advance(2);
                return new Token(TokenKind.Atom, ConvertedText(start, 2), SpanFrom(start), layout);
            }

            Advance();
            // c already includes character conversion; token spans still describe the source.
            var punctuation = c switch
            {
                '(' => "(",
                ')' => ")",
                '[' => "[",
                ']' => "]",
                '{' => "{",
                '}' => "}",
                ',' => ",",
                '|' => "|",
                _ => throw new InvalidOperationException($"Unexpected punctuation '{c}'."),
            };
            return new Token(TokenKind.Punctuation, punctuation, SpanFrom(start), layout);
        }

        if (c is '!' or ';')
        {
            Advance();
            return new Token(TokenKind.Atom, ConvertedText(start, 1), SpanFrom(start), layout);
        }

        if (char.IsAsciiDigit(c))
        {
            return ReadNumber(start, layout);
        }

        var variable = c == '_' || CharacterClass.IsUpper(code);
        if (variable || IsAtomStart(code))
        {
            Advance(width);
            while (_position < _text.Length && IsAlphanumericAt(_position, out var step))
                Advance(step);

            var kind = variable ? TokenKind.Variable : TokenKind.Atom;
            return new Token(kind, ConvertedText(start, _position - start), SpanFrom(start), layout);
        }

        if (IsSolo(code))
        {
            Advance(width);
            return new Token(TokenKind.Atom, ConvertedText(start, width), SpanFrom(start), layout);
        }

        if (c == '\'')
        {
            var name = ReadQuoted('\'', out _);
            return new Token(TokenKind.Atom, name, SpanFrom(start), layout, Quoted: true);
        }

        if (c == '"')
        {
            var value = ReadQuoted('"', out _);
            return new Token(TokenKind.String, value, SpanFrom(start), layout);
        }

        if (c == '`')
        {
            var name = ReadQuoted('`', out _);
            return new Token(TokenKind.Atom, name, SpanFrom(start), layout, Quoted: true, BackQuoted: true);
        }

        if (SymbolCharacters.Contains(c, StringComparison.Ordinal))
        {
            while (_position < _text.Length && SymbolCharacters.Contains(InputAt(_position), StringComparison.Ordinal))
            {
                Advance();
            }

            var symbol = ConvertedText(start, _position - start);

            // Modern and single-term reads accept a local EOF; programs and clause scanning require layout or a comment.
            if (
                symbol == "."
                && (
                    (_position >= _text.Length && (!(_flags?.IsoReading ?? false) || _allowEndAtEof))
                    || IsLayout(InputAt(_position))
                    || InputAt(_position) == '%'
                )
            )
            {
                return new Token(TokenKind.End, symbol, SpanFrom(start), layout);
            }

            return new Token(TokenKind.Atom, symbol, SpanFrom(start), layout);
        }

        // Unreachable: the loop above only exits on a character one of the branches handles.
        throw new InvalidOperationException($"Unhandled token start character '{c}'.");
    }

    private static bool IsStructural(char c) => c is '(' or ')' or '[' or ']' or '{' or '}' or ',' or '|' or '!' or ';';

    /// <summary>Whether characters are Unicode code points rather than UTF-16 code units.</summary>
    private bool CodePoints => _flags?.CodePointCharacters ?? true;

    /// <summary>Whether Modern's implementation-specific lexical additions are enabled.</summary>
    private bool ModernSyntax => _flags?.IsoReading != true;

    /// <summary>Whether an underscore and following layout text separate digit groups in integer literals.</summary>
    private bool DigitSeparators => _flags?.DigitSeparators ?? true;

    /// <summary>
    /// The character at <paramref name="position"/> and its width in code units: a surrogate pair is
    /// one character when characters are code points; otherwise it is the converted code unit.
    /// </summary>
    private (int Code, int Width) CharacterAt(int position)
    {
        if (CodePoints && position < _text.Length && CodePointText.IsPairAt(_text, position))
        {
            return (Convert(char.ConvertToUtf32(_text[position], _text[position + 1])), 2);
        }

        if (position < 0 || position >= _text.Length)
        {
            return ('\0', 1);
        }

        var input = _text[position];
        return (input is '\'' or '"' or '`' || (CodePoints && char.IsSurrogate(input)) ? input : Convert(input), 1);
    }

    private bool IsAlphanumericAt(int position, out int width)
    {
        var c = _text[position];
        if (char.IsAscii(c) && !_convertCharacters)
        {
            width = 1;
            return c == '_' || char.IsAsciiLetterOrDigit(c);
        }

        (var code, width) = CharacterAt(position);
        return CharacterClass.IsNameContinue(code, ModernSyntax);
    }

    /// <summary>
    /// Whether <paramref name="code"/> starts an atom made of letters. A character outside ASCII
    /// starts one when it may start an identifier — every letter, and in <c>Modern</c> the letter
    /// numbers too — and is not an uppercase letter, which starts a variable.
    /// </summary>
    private bool IsAtomStart(int code) => CharacterClass.IsNameStart(code, ModernSyntax);

    /// <summary>Whether <paramref name="code"/> is a one-character atom by itself: a symbol outside ASCII in <c>Modern</c>.</summary>
    private bool IsSolo(int code) => ModernSyntax && CharacterClass.IsSolo(code);

    private bool IsLayout(char c) => ModernSyntax ? char.IsWhiteSpace(c) : c is ' ' or '\t' or '\n' or '\v' or '\f' or '\r';

    private char Peek(int offset) => InputAt(_position + offset);

    private char RawPeek(int offset) => _position + offset < _text.Length ? _text[_position + offset] : '\0';

    /// <summary>
    /// The code unit at <paramref name="position"/>, through character conversion. A converted
    /// character outside the Basic Multilingual Plane is no source structure the lexer compares
    /// against, so it reads as U+FFFF here; <see cref="CharacterAt"/> carries its real code.
    /// </summary>
    private char InputAt(int position)
    {
        if (position < 0 || position >= _text.Length)
        {
            return '\0';
        }

        var input = _text[position];
        if (input is '\'' or '"' or '`' || (CodePoints && char.IsSurrogate(input)))
        {
            return input;
        }

        return AsCodeUnit(Convert(input));
    }

    private static char AsCodeUnit(int converted) => converted <= char.MaxValue ? (char)converted : '\uFFFF';

    private int Convert(int code) => _convertCharacters ? _conversions!.Convert(code) : code;

    private static string[] SingleCharacters()
    {
        var characters = new string[128];
        for (var i = 0; i < characters.Length; i++)
            characters[i] = ((char)i).ToString();
        return characters;
    }

    // Share single ASCII characters across reads. Only larger inputs pay for a
    // per-lexer table, with a bound on both the number and length of its strings.
    private string SourceText(int start, int length)
    {
        if (length == 1 && char.IsAscii(_text[start]))
            return Ascii[_text[start]];
        if (_text.Length < 1024 || length is < 2 or > 64)
            return _text.Substring(start, length);

        return ShortSpelling(start, length);
    }

    private string ShortSpelling(int start, int length)
    {
        // Keep two spellings per bucket so alternating names can share it.
        // Only the complete span decides equality.
        const int bucketCount = 64;
        var text = _text.AsSpan(start, length);
        var index = (text[0] * 31 + text[^1] * 2 + length) & (bucketCount - 1);
        var buckets = _spellings ??= new (string?, string?)[bucketCount];
        ref var bucket = ref buckets[index];
        if (bucket.Recent is not null && text.SequenceEqual(bucket.Recent))
            return bucket.Recent;

        var spelling = bucket.Previous;
        if (spelling is null || !text.SequenceEqual(spelling))
            spelling = text.ToString();
        bucket.Previous = bucket.Recent;
        bucket.Recent = spelling;
        return spelling;
    }

    /// <summary>
    /// The source text between two code-unit positions, each character converted. Conversion works per
    /// character — per code point in the default mode — and may change the UTF-16 length.
    /// </summary>
    private string ConvertedText(int start, int length) =>
        _convertCharacters ? ApplyConversions(start, length, _conversions!) : SourceText(start, length);

    private string ApplyConversions(int start, int length, CharacterConversionTable conversions)
    {
        // Most tokens survive conversion unchanged. Copy source runs only
        // when a mapping actually changes a character.
        StringBuilder? converted = null;
        var runStart = start;
        for (var index = start; index < start + length; )
        {
            var (code, width) = CharacterClass.At(_text, index, CodePoints);
            var output = code is '\'' or '"' or '`' ? code : conversions.Convert(code);
            if (output != code)
            {
                converted ??= new StringBuilder(length);
                converted.Append(_text, runStart, index - runStart);
                if (output <= char.MaxValue)
                    converted.Append((char)output);
                else
                    converted.Append(char.ConvertFromUtf32(output));
                runStart = index + width;
            }

            index += width;
        }

        return converted is null
            ? SourceText(start, length)
            : converted.Append(_text, runStart, start + length - runStart).ToString();
    }

    private void Advance(int count = 1)
    {
        for (var index = 0; index < count && _position < _text.Length; index++)
        {
            if (_text[_position] == '\n')
            {
                _line++;
                _lineStart = _position + 1;
            }

            _position++;
        }
    }

    private bool SkipLayout()
    {
        var before = _position;
        while (_position < _text.Length)
        {
            var c = InputAt(_position);
            if (c == '\n')
            {
                Advance();
            }
            else if (IsLayout(c))
            {
                Advance();
            }
            else if (c == '%')
            {
                var commentStart = _position;
                while (_position < _text.Length && InputAt(_position) != '\n')
                {
                    Advance();
                }
                CommentRead?.Invoke(commentStart, _position);
            }
            else if (c == '/' && Peek(1) == '*')
            {
                var commentStart = _position;
                Advance(2);
                while (_position < _text.Length && !(InputAt(_position) == '*' && Peek(1) == '/'))
                {
                    Advance();
                }

                if (_position >= _text.Length)
                {
                    Report(DiagnosticIds.UnterminatedQuoted, "Unterminated block comment.", SpanFrom(commentStart));
                    CommentRead?.Invoke(commentStart, _position);
                }
                else
                {
                    Advance(2);
                    CommentRead?.Invoke(commentStart, _position - 1);
                }
            }
            else
            {
                break;
            }
        }

        return _position != before;
    }

    private Token ReadNumber(int start, bool layout)
    {
        if (InputAt(_position) == '0' && Peek(1) == '\'' && StartsCharacterCode())
        {
            Advance(2);
            if (_position >= _text.Length)
            {
                Report(DiagnosticIds.InvalidNumber, "Unterminated character-code literal.", SpanFrom(start));
                return new Token(TokenKind.Integer, "0", SpanFrom(start), layout);
            }

            int code;
            if (_text[_position] == '\\')
            {
                var builder = new StringBuilder();
                ReadEscape(builder);
                code =
                    builder.Length == 0 ? 0
                    : CodePoints && builder.Length == 2 && char.IsHighSurrogate(builder[0])
                        ? char.ConvertToUtf32(builder[0], builder[1])
                    : builder[0];
            }
            else if (_text[_position] == '\'')
            {
                Advance(2);
                code = '\'';
            }
            else if (CodePoints && CodePointText.IsPairAt(_text, _position))
            {
                code = char.ConvertToUtf32(_text[_position], _text[_position + 1]);
                Advance(2);
            }
            else
            {
                code = _text[_position];

                // The character is a single quoted character, so the rule for quoted text holds:
                // a control or layout character other than the space has to be written as an escape.
                if (code != ' ' && (char.IsControl((char)code) || IsLayout((char)code)))
                {
                    Report(
                        DiagnosticIds.InvalidQuotedCharacter,
                        "Control and layout characters in a character-code literal must use an escape sequence.",
                        SpanFrom(_position)
                    );
                }

                Advance();
            }

            return new Token(TokenKind.Integer, ConvertedText(start, _position - start), SpanFrom(start), layout, Integer: code);
        }

        // 0x, 0o, and 0b begin a radix literal only before one of its digits; otherwise the
        // integer 0 ends there and a name follows, so 0xor 2 is 0 xor 2.
        var radix = InputAt(_position) == '0' ? RadixOf(Peek(1)) : 0;
        if (radix != 0 && IsRadixDigit(Peek(2), radix))
        {
            Advance(2);
            var radixDigits = ReadDigits(c => IsRadixDigit(c, radix), out _);

            BigInteger radixValue = 0;
            foreach (var digit in radixDigits)
            {
                radixValue =
                    (radixValue * radix) + (char.IsAsciiDigit(digit) ? digit - '0' : char.ToLowerInvariant(digit) - 'a' + 10);
            }

            var overflow = radixValue > long.MaxValue;
            return new Token(
                TokenKind.Integer,
                ConvertedText(start, _position - start),
                SpanFrom(start),
                layout,
                Integer: overflow ? 0 : (long)radixValue,
                IntegerOverflow: overflow,
                Big: overflow ? radixValue : default
            );
        }

        var digits = ReadDigits(char.IsAsciiDigit, out var separated);

        var isFloat = false;
        if (!separated && _position < _text.Length && InputAt(_position) == '.' && char.IsAsciiDigit(Peek(1)))
        {
            isFloat = true;
            Advance();
            while (_position < _text.Length && char.IsAsciiDigit(InputAt(_position)))
            {
                Advance();
            }
        }

        if (isFloat && _position < _text.Length && (InputAt(_position) is 'e' or 'E'))
        {
            var exponentOffset = Peek(1) is '+' or '-' ? 2 : 1;
            if (char.IsAsciiDigit(Peek(exponentOffset)))
            {
                isFloat = true;
                Advance(exponentOffset);
                while (_position < _text.Length && char.IsAsciiDigit(InputAt(_position)))
                {
                    Advance();
                }
            }
        }

        if (
            !isFloat
            && _position < _text.Length
            && InputAt(_position) == 'r'
            && char.IsAsciiDigit(Peek(1))
            && (_flags?.RationalLiterals ?? true)
            && !StartsDeclaredOperator()
        )
        {
            var numeratorText = digits;
            Advance();
            var denominatorText = ReadDigits(char.IsAsciiDigit, out _);

            var numerator = BigInteger.Parse(numeratorText, NumberStyles.None, CultureInfo.InvariantCulture);
            var denominator = BigInteger.Parse(denominatorText, NumberStyles.None, CultureInfo.InvariantCulture);
            var rationalSpan = SpanFrom(start);
            if (denominator.IsZero)
            {
                Report(DiagnosticIds.InvalidNumber, "A rational literal cannot have a zero denominator.", rationalSpan);
                return new Token(TokenKind.Integer, ConvertedText(start, _position - start), rationalSpan, layout);
            }

            return new Token(
                TokenKind.Integer,
                ConvertedText(start, _position - start),
                rationalSpan,
                layout,
                Big: numerator,
                RationalDenominator: denominator
            );
        }

        // ReadDigits already converted the full decimal integer.
        var literal = isFloat ? ConvertedText(start, _position - start) : digits;
        var span = SpanFrom(start);

        if (isFloat)
        {
            var value = double.Parse(literal, CultureInfo.InvariantCulture);
            return new Token(TokenKind.Float, literal, span, layout, Float: value, FloatOverflow: double.IsInfinity(value));
        }

        if (!long.TryParse(literal, NumberStyles.None, CultureInfo.InvariantCulture, out var integer))
        {
            var big = BigInteger.Parse(literal, NumberStyles.None, CultureInfo.InvariantCulture);
            return new Token(TokenKind.Integer, literal, span, layout, IntegerOverflow: true, Big: big);
        }

        return new Token(TokenKind.Integer, literal, span, layout, Integer: integer);
    }

    // ISO tokenizes 1r3 as 1 followed by the name r3. Preserve that reading
    // when the name can follow an operand, even for a zero denominator.
    private bool StartsDeclaredOperator()
    {
        if (Operators is null)
        {
            return false;
        }

        var end = _position;
        while (end < _text.Length && IsAlphanumericAt(end, out var width))
        {
            end += width;
        }

        return Operators.TryGetInfixOrPostfix(ConvertedText(_position, end - _position), out _);
    }

    /// <summary>
    /// Reads a run of digits, each converted, and returns their text. In Modern a single underscore
    /// followed by layout text — white space and comments — separates digit groups and is dropped
    /// from the value (SWI-Prolog's digit separators); <paramref name="separated"/> tells the caller
    /// a run used one, because a separated run is an integer: floats never take separators, so the
    /// run must not continue into a fraction or exponent. An underscore that no digit follows starts
    /// the next token instead.
    /// </summary>
    private string ReadDigits(Func<char, bool> isDigit, out bool separated)
    {
        var start = _position;
        StringBuilder? cleaned = null;
        separated = false;

        while (_position < _text.Length)
        {
            var c = InputAt(_position);
            if (isDigit(c))
            {
                cleaned?.Append(c);
                Advance();
                continue;
            }

            if (c != '_' || !DigitSeparators || _position == start)
            {
                break;
            }

            var mark = _position;
            var markLine = _line;
            var markLineStart = _lineStart;
            Advance();
            SkipLayout();
            if (!isDigit(InputAt(_position)))
            {
                _position = mark;
                _line = markLine;
                _lineStart = markLineStart;
                break;
            }

            cleaned ??= new StringBuilder(ConvertedText(start, mark - start));
            separated = true;
        }

        return cleaned?.ToString() ?? ConvertedText(start, _position - start);
    }

    /// <summary>
    /// Whether the <c>0'</c> here begins a character-code literal. ISO reads one only before a
    /// single quoted character, so before an undoubled quote or a line continuation, which denotes
    /// no character, the token is the integer 0 and the quote begins the next token: <c>0''1</c> is
    /// <c>0 '' 1</c>, and <c>0'\</c>, a newline, then <c>+'1</c> is <c>0 + 1</c>.
    /// </summary>
    private bool StartsCharacterCode() =>
        RawPeek(2) switch
        {
            '\'' => RawPeek(3) == '\'',
            '\\' => RawPeek(3) != '\n',
            _ => true,
        };

    private static int RadixOf(char marker) =>
        marker switch
        {
            'x' => 16,
            'o' => 8,
            'b' => 2,
            _ => 0,
        };

    private static bool IsRadixDigit(char c, int radix) =>
        radix switch
        {
            16 => char.IsAsciiHexDigit(c),
            8 => c is >= '0' and <= '7',
            _ => c is '0' or '1',
        };

    private string ReadQuoted(char quote, out bool terminated)
    {
        var start = _position;
        Advance();
        var contentStart = _position;
        // Plain quoted text is already its decoded value. Allocate a builder only when
        // decoding or diagnostic recovery changes the source characters.
        StringBuilder? builder = null;
        terminated = false;

        while (_position < _text.Length)
        {
            var c = _text[_position];
            if (c == quote)
            {
                if (RawPeek(1) == quote)
                {
                    builder ??= new StringBuilder(_text, contentStart, _position - contentStart, capacity: 0);
                    builder.Append(quote);
                    _position += 2;
                    continue;
                }

                _position++;
                terminated = true;
                break;
            }

            if (c == '\\')
            {
                builder ??= new StringBuilder(_text, contentStart, _position - contentStart, capacity: 0);
                ReadEscape(builder);
                continue;
            }

            if (c != ' ' && (char.IsControl(c) || IsLayout(c)))
            {
                builder ??= new StringBuilder(_text, contentStart, _position - contentStart, capacity: 0);
                Report(
                    DiagnosticIds.InvalidQuotedCharacter,
                    "Control and layout characters inside quoted text must use an escape sequence.",
                    SpanFrom(_position)
                );
                Advance();
                continue;
            }

            builder?.Append(c);
            // Classification above excludes newlines, so only the offset changes.
            _position++;
        }

        if (!terminated)
        {
            Report(
                DiagnosticIds.UnterminatedQuoted,
                $"Unterminated {(quote == '"' ? "string" : "quoted atom")}.",
                SpanFrom(start)
            );
        }

        return builder?.ToString() ?? SourceText(contentStart, _position - contentStart - (terminated ? 1 : 0));
    }

    private void ReadEscape(StringBuilder builder)
    {
        var start = _position;
        Advance();
        if (_position >= _text.Length)
        {
            Report(DiagnosticIds.InvalidEscape, "Unterminated escape sequence.", SpanFrom(start));
            return;
        }

        var c = _text[_position];
        Advance();

        switch (c)
        {
            case 'n':
                builder.Append('\n');
                return;
            case 't':
                builder.Append('\t');
                return;
            case 'r':
                builder.Append('\r');
                return;
            case 'a':
                builder.Append('\a');
                return;
            case 'b':
                builder.Append('\b');
                return;
            case 'f':
                builder.Append('\f');
                return;
            case 'v':
                builder.Append('\v');
                return;
            // SWI-Prolog's escape character, which ISO does not have.
            case 'e' when ModernSyntax:
                builder.Append('\u001b');
                return;
            case '\\' or '\'' or '"' or '`':
                builder.Append(c);
                return;
            case '\n':
                return;
            case 'x':
                ReadNumericEscape(builder, start, radix: 16, "hexadecimal");
                return;
            case 'u' when ModernSyntax:
                ReadFixedEscape(builder, start, 'u', digits: 4);
                return;
            case 'U' when ModernSyntax:
                ReadFixedEscape(builder, start, 'U', digits: 8);
                return;
            case >= '0' and <= '7':
                ReadNumericEscape(builder, start, radix: 8, "octal", firstDigit: c - '0');
                return;

            default:
                Report(DiagnosticIds.InvalidEscape, $"Unrecognised escape sequence '\\{c}'.", SpanFrom(start));
                return;
        }
    }

    private void ReadNumericEscape(StringBuilder builder, int start, int radix, string description, int? firstDigit = null)
    {
        var digitsStart = _position;
        var value = firstDigit ?? 0;
        var overflow = false;
        var largest = CodePoints ? 0x10FFFF : char.MaxValue;
        while (_position < _text.Length && IsEscapeDigit(_text[_position], radix))
        {
            var digit = EscapeDigitValue(_text[_position]);
            if (value > (largest - digit) / radix)
            {
                overflow = true;
            }
            else if (!overflow)
            {
                value = (value * radix) + digit;
            }

            Advance();
        }

        if (_position == digitsStart && firstDigit is null)
        {
            Report(DiagnosticIds.InvalidEscape, $"Expected {description} digits in numeric escape.", SpanFrom(start));
            return;
        }

        if (_position >= _text.Length || _text[_position] != '\\')
        {
            Report(DiagnosticIds.InvalidEscape, "Expected '\\' to terminate numeric escape.", SpanFrom(start));
            return;
        }

        Advance();
        if (overflow)
        {
            Report(DiagnosticIds.InvalidEscape, "Numeric escape exceeds the supported character range.", SpanFrom(start));
            return;
        }

        AppendEscapedCode(builder, start, value);
    }

    /// <summary>
    /// <c>\uXXXX</c> and <c>\UXXXXXXXX</c>: exactly four or eight hexadecimal digits naming a character,
    /// as SWI-Prolog reads them. ISO has no such escape, so strict ISO mode never reaches here.
    /// </summary>
    private void ReadFixedEscape(StringBuilder builder, int start, char letter, int digits)
    {
        long value = 0;
        for (var index = 0; index < digits; index++)
        {
            if (_position >= _text.Length || !char.IsAsciiHexDigit(_text[_position]))
            {
                Report(
                    DiagnosticIds.InvalidEscape,
                    $"Expected {digits} hexadecimal digits in '\\{letter}' escape.",
                    SpanFrom(start)
                );
                return;
            }

            value = (value * 16) + EscapeDigitValue(_text[_position]);
            Advance();
        }

        if (value > 0x10FFFF)
        {
            Report(DiagnosticIds.InvalidEscape, "Numeric escape exceeds the supported character range.", SpanFrom(start));
            return;
        }

        AppendEscapedCode(builder, start, (int)value);
    }

    /// <summary>
    /// Appends an escaped character. When characters are code points a surrogate names no character,
    /// so an escape can neither produce one nor be joined with another into a pair.
    /// </summary>
    private void AppendEscapedCode(StringBuilder builder, int start, int value)
    {
        if (CodePoints && value is >= 0xD800 and <= 0xDFFF)
        {
            Report(DiagnosticIds.InvalidEscape, "A surrogate code is not a character.", SpanFrom(start));
            return;
        }

        if (value <= char.MaxValue)
        {
            builder.Append((char)value);
        }
        else
        {
            builder.Append(char.ConvertFromUtf32(value));
        }
    }

    private static bool IsEscapeDigit(char c, int radix) => radix == 16 ? char.IsAsciiHexDigit(c) : c is >= '0' and <= '7';

    private static int EscapeDigitValue(char c) => char.IsAsciiDigit(c) ? c - '0' : char.ToLowerInvariant(c) - 'a' + 10;

    private SourceSpan SpanFrom(int start)
    {
        var length = Math.Max(1, _position - start);
        if (start >= _lineStart)
        {
            return new(start, length, _line, start - _lineStart + 1);
        }

        // A continuation or an unterminated token can span lines. Use physical
        // newlines in the original source, just as Advance does before conversion.
        var line = _line - _text.AsSpan(start, _position - start).Count('\n');
        var column = start - _text.AsSpan(0, start).LastIndexOf('\n');
        return new(start, length, line, column);
    }

    private void Report(string id, string message, SourceSpan span) =>
        _diagnostics.Add(new Diagnostic(id, DiagnosticSeverity.Error, message, span, _fileName));
}
