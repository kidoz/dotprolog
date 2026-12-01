using System.Text;

namespace DotProlog.Runtime;

/// <summary>
/// The stream predicates: opening and closing, choosing the current stream, reading terms and
/// characters, and writing to a named stream.
/// </summary>
/// <remarks>
/// <para>
/// A stream is named by <c>'$stream'(N)</c> or by an alias atom. Reading a term needs a parser,
/// which the runtime deliberately cannot reference, so it goes out through
/// <see cref="IRuntimeCompiler"/> — the same compiler seam <c>assertz/1</c> and <c>consult/1</c>
/// already use.
/// </para>
/// <para>
/// Text streams carry terms and characters, while binary streams carry bytes. Disk streams expose
/// opaque positions, and each input stream owns the EOF action selected when it was opened.
/// </para>
/// </remarks>
internal static class StreamBuiltins
{
    private const string StreamFunctor = "$stream";

    internal static void Register(BuiltinRegistry registry)
    {
        registry.Register("open", 3, static machine => Open(machine, options: -1));
        registry.Register("open", 4, static machine => Open(machine, options: 3));
        registry.Register("close", 1, static machine => Close(machine, options: -1));
        registry.Register("close", 2, static machine => Close(machine, options: 1));
        registry.Register("current_input", 1, static machine => Current(machine, input: true));
        registry.Register("current_output", 1, static machine => Current(machine, input: false));
        registry.Register("set_input", 1, static machine => Set(machine, input: true));
        registry.Register("set_output", 1, static machine => Set(machine, input: false));
        registry.RegisterNondeterministic("current_stream", 1, static machine => CurrentStream(machine, 0), CurrentStream);
        registry.RegisterNondeterministic("stream_property", 2, static machine => StreamProperty(machine, 0), StreamProperty);

        registry.Register("read", 1, static machine => Read(machine, stream: -1, term: 0, options: -1));
        registry.Register("read", 2, static machine => Read(machine, stream: 0, term: 1, options: -1));
        registry.Register("read_term", 2, static machine => Read(machine, stream: -1, term: 0, options: 1));
        registry.Register("read_term", 3, static machine => Read(machine, stream: 0, term: 1, options: 2));
        registry.Register("$read", 2, static machine => Read(machine, stream: -1, term: 1, options: -1, Context(machine, 0)));
        registry.Register("$read", 3, static machine => Read(machine, stream: 1, term: 2, options: -1, Context(machine, 0)));
        registry.Register("$read_term", 3, static machine => Read(machine, stream: -1, term: 1, options: 2, Context(machine, 0)));
        registry.Register("$read_term", 4, static machine => Read(machine, stream: 1, term: 2, options: 3, Context(machine, 0)));

        registry.Register("get_char", 1, static machine => GetChar(machine, stream: -1, target: 0, consume: true));
        registry.Register("get_char", 2, static machine => GetChar(machine, stream: 0, target: 1, consume: true));
        registry.Register("peek_char", 1, static machine => GetChar(machine, stream: -1, target: 0, consume: false));
        registry.Register("peek_char", 2, static machine => GetChar(machine, stream: 0, target: 1, consume: false));
        registry.Register("put_char", 1, static machine => PutChar(machine, stream: -1, source: 0));
        registry.Register("put_char", 2, static machine => PutChar(machine, stream: 0, source: 1));
        registry.Register("get_code", 1, static machine => GetCode(machine, stream: -1, target: 0, consume: true));
        registry.Register("get_code", 2, static machine => GetCode(machine, stream: 0, target: 1, consume: true));
        registry.Register("peek_code", 1, static machine => GetCode(machine, stream: -1, target: 0, consume: false));
        registry.Register("peek_code", 2, static machine => GetCode(machine, stream: 0, target: 1, consume: false));
        registry.Register("put_code", 1, static machine => PutCode(machine, stream: -1, source: 0));
        registry.Register("put_code", 2, static machine => PutCode(machine, stream: 0, source: 1));
        registry.Register("get_byte", 1, static machine => GetByte(machine, stream: -1, target: 0, consume: true));
        registry.Register("get_byte", 2, static machine => GetByte(machine, stream: 0, target: 1, consume: true));
        registry.Register("peek_byte", 1, static machine => GetByte(machine, stream: -1, target: 0, consume: false));
        registry.Register("peek_byte", 2, static machine => GetByte(machine, stream: 0, target: 1, consume: false));
        registry.Register("put_byte", 1, static machine => PutByte(machine, stream: -1, source: 0));
        registry.Register("put_byte", 2, static machine => PutByte(machine, stream: 0, source: 1));

        registry.Register("at_end_of_stream", 0, static machine => AtEnd(machine, stream: -1));
        registry.Register("at_end_of_stream", 1, static machine => AtEnd(machine, stream: 0));
        registry.Register("set_stream_position", 2, SetStreamPosition);

        registry.Register("nl", 0, static machine => WriteText(machine, stream: -1, "\n"));
        registry.Register("write", 1, static machine => WriteTerm(machine, stream: -1, term: 0, false, false, true));
        registry.Register("print", 1, static machine => WriteTerm(machine, stream: -1, term: 0, false, false, false));
        registry.Register("writeq", 1, static machine => WriteTerm(machine, stream: -1, term: 0, true, false, true));
        registry.Register("writeln", 1, WriteLine);
        registry.Register("write_canonical", 1, static machine => WriteTerm(machine, stream: -1, term: 0, true, true, false));
        registry.Register("nl", 1, static machine => WriteText(machine, stream: 0, "\n"));
        registry.Register("write", 2, static machine => WriteTerm(machine, stream: 0, term: 1, false, false, true));
        registry.Register("print", 2, static machine => WriteTerm(machine, stream: 0, term: 1, false, false, false));
        registry.Register("writeq", 2, static machine => WriteTerm(machine, stream: 0, term: 1, true, false, true));
        registry.Register("write_canonical", 2, static machine => WriteTerm(machine, stream: 0, term: 1, true, true, false));
        registry.Register("write_term", 2, static machine => WriteTermOptions(machine, stream: -1, term: 0, options: 1));
        registry.Register("write_term", 3, static machine => WriteTermOptions(machine, stream: 0, term: 1, options: 2));
        registry.Register(
            "$write",
            2,
            static machine => WriteTerm(machine, stream: -1, term: 1, false, false, true, Context(machine, 0).Operators)
        );
        registry.Register(
            "$write",
            3,
            static machine => WriteTerm(machine, stream: 1, term: 2, false, false, true, Context(machine, 0).Operators)
        );
        registry.Register(
            "$writeq",
            2,
            static machine => WriteTerm(machine, stream: -1, term: 1, true, false, true, Context(machine, 0).Operators)
        );
        registry.Register(
            "$writeq",
            3,
            static machine => WriteTerm(machine, stream: 1, term: 2, true, false, true, Context(machine, 0).Operators)
        );
        registry.Register(
            "$write_term",
            3,
            static machine => WriteTermOptions(machine, stream: -1, term: 1, options: 2, Context(machine, 0).Operators)
        );
        registry.Register(
            "$write_term",
            4,
            static machine => WriteTermOptions(machine, stream: 1, term: 2, options: 3, Context(machine, 0).Operators)
        );
        registry.Register("flush_output", 0, static machine => Flush(machine, stream: -1));
        registry.Register("flush_output", 1, static machine => Flush(machine, stream: 0));

        // Reading a term out of an atom, which is read_term_from_atom/3 without a stream.
        registry.Register("$read_from_atom", 3, ReadFromAtom);

        // The two halves of with_output_to/2; see the standard library for how they are used.
        registry.Register("$capture_begin", 0, CaptureBegin);
        registry.Register("$capture_end", 1, CaptureEnd);
        registry.Register(
            "$output_begin",
            1,
            static machine =>
            {
                var stream = Resolve(machine, 0, input: false);
                machine.Streams.BeginOutputScope(stream);
                return true;
            }
        );
        registry.Register(
            "$output_end",
            0,
            static machine =>
            {
                // Called with no capture in progress, there would be nothing to restore.
                if (!machine.Streams.HasOutputScope)
                {
                    throw PrologErrors.System(machine);
                }

                machine.Streams.EndOutputScope();
                return true;
            }
        );
        registry.Register(
            "$output_sink",
            2,
            static machine =>
                machine.Unify(
                    machine.Argument(1),
                    Cell.Atom(machine.Symbols.InternAtom(IsCaptureSink(machine, 0) ? "capture" : "stream"))
                )
        );
        registry.Register(
            "$deliver_capture",
            2,
            static machine =>
                DeliverCapture(machine, machine.Argument(0), PrologText.Read(machine, machine.Argument(1), TextKinds.String))
        );
    }

    /// <summary>
    /// Classifies the output sink of <c>with_output_to/2</c> or <c>format/3</c> before anything runs,
    /// with SWI's errors: <see langword="true"/> for a capture term — <c>atom/1</c>, <c>string/1</c>,
    /// <c>codes/1,2</c>, or <c>chars/1,2</c> — and <see langword="false"/> for an output stream or
    /// alias, which is resolved here so a missing one fails before the goal or format runs.
    /// </summary>
    internal static bool IsCaptureSink(Machine machine, int index)
    {
        var sink = machine.Argument(index);
        if (sink.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (sink.Tag == CellTag.Structure)
        {
            var functor = machine.Symbols.GetFunctor(machine.HeapAt(sink.Index).Index);
            var name = machine.Symbols.AtomName(functor.NameAtom);
            if (
                (functor.Arity == 1 && name is "atom" or "string" or "codes" or "chars")
                || (functor.Arity == 2 && name is "codes" or "chars")
            )
            {
                return true;
            }
        }

        if (sink.Tag != CellTag.Atom && !TryStreamHandle(machine, sink, out _))
        {
            throw PrologErrors.Type(machine, "output", sink);
        }

        Resolve(machine, index, input: false);
        return false;
    }

    /// <summary>Unifies a capture sink validated by <see cref="IsCaptureSink"/> with captured text.</summary>
    internal static bool DeliverCapture(Machine machine, Cell sink, string text)
    {
        var functor = machine.Symbols.GetFunctor(machine.HeapAt(sink.Index).Index);
        var target = machine.HeapAt(sink.Index + 1);
        var tail = functor.Arity == 2 ? machine.HeapAt(sink.Index + 2) : Cell.Atom(machine.Symbols.EmptyList);

        return machine.Symbols.AtomName(functor.NameAtom) switch
        {
            "atom" => machine.Unify(target, Cell.Atom(machine.Symbols.InternAtom(text))),
            "string" => machine.Unify(target, Cell.String(machine.Symbols.InternAtom(text))),
            "codes" => machine.Unify(target, TextBuiltins.BuildText(machine, text, chars: false, tail)),
            _ => machine.Unify(target, TextBuiltins.BuildText(machine, text, chars: true, tail)),
        };
    }

    /// <summary>Builds the term that names <paramref name="stream"/> to a program.</summary>
    private static Cell StreamTerm(Machine machine, PrologStream stream) =>
        machine.CreateStructure(machine.Symbols.InternFunctor(StreamFunctor, 1), [Cell.Integer60(stream.Id)]);

    /// <summary>
    /// Resolves a stream argument, which may be <c>'$stream'(N)</c>, an alias, or absent — in which
    /// case the current input or output is used.
    /// </summary>
    private static PrologStream Resolve(Machine machine, int index, bool input, string? expectedType = "text")
    {
        PrologStream stream;
        if (index < 0)
        {
            stream = input ? machine.Streams.CurrentInput : machine.Streams.CurrentOutput;
        }
        else
        {
            var cell = machine.Argument(index);

            if (cell.Tag == CellTag.Reference)
            {
                throw PrologErrors.Instantiation(machine);
            }

            PrologStream? resolved;

            if (cell.Tag == CellTag.Atom)
            {
                resolved = machine.Streams.ByAlias(machine.Symbols.AtomName(cell.Index));
            }
            else if (TryStreamHandle(machine, cell, out var id))
            {
                resolved = machine.Streams.ById(id);
            }
            else
            {
                throw PrologErrors.Domain(machine, "stream_or_alias", cell);
            }

            stream = resolved ?? throw Existence(machine, "stream", cell);
        }

        if (input != stream.IsInput)
        {
            throw PrologErrors.Permission(machine, input ? "input" : "output", "stream", StreamCulprit(machine, index, stream));
        }

        if (expectedType is not null && stream.Type != expectedType)
        {
            throw PrologErrors.Permission(
                machine,
                input ? "input" : "output",
                stream.Type == "binary" ? "binary_stream" : "text_stream",
                StreamCulprit(machine, index, stream)
            );
        }

        return stream;
    }

    private static void ValidateExplicitStreamInstantiation(Machine machine, int index)
    {
        if (index >= 0 && machine.Argument(index).Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }
    }

    private static void ValidateExplicitStreamDomain(Machine machine, int index)
    {
        if (index < 0)
        {
            return;
        }

        var stream = machine.Argument(index);
        if (stream.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (stream.Tag != CellTag.Atom && !TryStreamHandle(machine, stream, out _))
        {
            throw PrologErrors.Domain(machine, "stream_or_alias", stream);
        }
    }

    private static InspectedOptionList InspectOptionList(Machine machine, int index)
    {
        var original = machine.Argument(index);
        List<Cell> elements = [];
        var tail = TermList.Read(machine, original, elements);

        if (tail.Tag == CellTag.Reference || elements.Any(element => machine.Dereference(element).Tag == CellTag.Reference))
        {
            throw PrologErrors.Instantiation(machine);
        }

        return new InspectedOptionList(original, elements, TermList.IsEmpty(machine, tail));
    }

    private static List<Cell> RequireProperOptionList(Machine machine, InspectedOptionList options)
    {
        if (!options.IsProper)
        {
            throw PrologErrors.Type(machine, "list", options.Original);
        }

        return options.Elements;
    }

    private readonly record struct InspectedOptionList(Cell Original, List<Cell> Elements, bool IsProper);

    private static Cell StreamCulprit(Machine machine, int index, PrologStream stream) =>
        index < 0 ? StreamTerm(machine, stream) : machine.Argument(index);

    private static PrologException Existence(Machine machine, string kind, Cell culprit)
    {
        var formal = machine.CreateStructure(
            machine.Symbols.InternFunctor("existence_error", 2),
            [Cell.Atom(machine.Symbols.InternAtom(kind)), culprit]
        );

        var error = machine.CreateStructure(machine.Symbols.InternFunctor("error", 2), [formal, machine.CreateVariable()]);
        return machine.CreateBall(
            error,
            $"existence_error({kind}, {TermWriter.ToDisplayString(machine, culprit, quoted: true)})"
        );
    }

    private static bool Open(Machine machine, int options)
    {
        var file = machine.Argument(0);
        var mode = machine.Argument(1);

        if (file.Tag == CellTag.Reference || mode.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        InspectedOptionList? inspectedOptions = options < 0 ? null : InspectOptionList(machine, options);

        if (mode.Tag != CellTag.Atom)
        {
            throw PrologErrors.Type(machine, "atom", mode);
        }

        var optionElements = inspectedOptions is null ? null : RequireProperOptionList(machine, inspectedOptions.Value);
        var target = machine.Argument(2);
        if (target.Tag != CellTag.Reference)
        {
            throw PrologErrors.Uninstantiation(machine, target);
        }

        if (file.Tag != CellTag.Atom)
        {
            throw PrologErrors.Domain(machine, "source_sink", file);
        }

        var modeName = machine.Symbols.AtomName(mode.Index);
        if (modeName is not ("read" or "write" or "append"))
        {
            throw PrologErrors.Domain(machine, "io_mode", mode);
        }

        var openOptions = optionElements is null
            ? new OpenOptions(null, "text", true, false, PrologStream.EofAction.EofCode)
            : ReadOpenOptions(machine, optionElements);

        if (openOptions.Alias is not null && machine.Streams.ByAlias(openOptions.Alias) is not null)
        {
            var alias = machine.CreateStructure(
                machine.Symbols.InternFunctor("alias", 1),
                [Cell.Atom(machine.Symbols.InternAtom(openOptions.Alias))]
            );
            throw PrologErrors.Permission(machine, "open", "source_sink", alias);
        }

        var path = machine.Symbols.AtomName(file.Index);

        PrologStream stream;
        try
        {
            stream = machine.Streams.Open(
                path,
                modeName,
                openOptions.Alias,
                openOptions.Type,
                openOptions.Reposition,
                openOptions.EofAction,
                openOptions.RequireReposition
            );
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            if (modeName == "read")
            {
                throw Existence(machine, "source_sink", file);
            }

            throw PrologErrors.Permission(machine, "open", "source_sink", file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw PrologErrors.Permission(machine, "open", "source_sink", file);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException)
        {
            throw PrologErrors.Domain(machine, "source_sink", file);
        }

        return machine.Unify(target, StreamTerm(machine, stream));
    }

    /// <summary>Reads the supported ISO options of <c>open/4</c>; unknown options are rejected.</summary>
    private static OpenOptions ReadOpenOptions(Machine machine, List<Cell> options)
    {
        var result = new OpenOptions(null, "text", true, false, PrologStream.EofAction.EofCode);

        foreach (var element in options)
        {
            var option = machine.Dereference(element);

            if (option.Tag == CellTag.Reference)
            {
                throw PrologErrors.Instantiation(machine);
            }

            if (option.Tag != CellTag.Structure || machine.Symbols.ArityOf(machine.HeapAt(option.Index).Index) != 1)
            {
                throw PrologErrors.Domain(machine, "stream_option", option);
            }

            var functor = machine.Symbols.GetFunctor(machine.HeapAt(option.Index).Index);
            var value = machine.Dereference(machine.HeapAt(option.Index + 1));
            var name = machine.Symbols.AtomName(functor.NameAtom);

            if (name is not ("alias" or "type" or "reposition" or "eof_action"))
            {
                throw PrologErrors.Domain(machine, "stream_option", option);
            }

            if (value.Tag == CellTag.Reference)
            {
                throw PrologErrors.Instantiation(machine);
            }

            if (value.Tag != CellTag.Atom)
            {
                throw PrologErrors.Domain(machine, "stream_option", option);
            }

            var atom = machine.Symbols.AtomName(value.Index);
            result = name switch
            {
                "alias" => result with { Alias = atom },
                "type" when atom is "text" or "binary" => result with { Type = atom },
                "reposition" when atom is "true" or "false" => result with
                {
                    Reposition = atom == "true",
                    RequireReposition = atom == "true",
                },
                "eof_action" when TryEofAction(atom, out var eofAction) => result with { EofAction = eofAction },
                _ => throw PrologErrors.Domain(machine, "stream_option", option),
            };
        }

        return result;
    }

    private readonly record struct OpenOptions(
        string? Alias,
        string Type,
        bool Reposition,
        bool RequireReposition,
        PrologStream.EofAction EofAction
    );

    private static bool Close(Machine machine, int options)
    {
        ValidateExplicitStreamInstantiation(machine, 0);
        var optionElements = options < 0 ? null : RequireProperOptionList(machine, InspectOptionList(machine, options));
        ValidateExplicitStreamDomain(machine, 0);
        var force = optionElements is not null && ReadCloseOptions(machine, optionElements);
        var stream = ResolveEither(machine, 0);

        try
        {
            machine.Streams.Close(stream, force);
        }
        catch (Exception error) when (IsIoFailure(error))
        {
            throw PrologErrors.System(machine);
        }

        return true;
    }

    private static bool ReadCloseOptions(Machine machine, List<Cell> options)
    {
        var force = false;

        foreach (var element in options)
        {
            var option = machine.Dereference(element);
            if (option.Tag == CellTag.Reference)
            {
                throw PrologErrors.Instantiation(machine);
            }

            if (option.Tag != CellTag.Structure || machine.Symbols.ArityOf(machine.HeapAt(option.Index).Index) != 1)
            {
                throw PrologErrors.Domain(machine, "close_option", option);
            }

            var functor = machine.Symbols.GetFunctor(machine.HeapAt(option.Index).Index);
            var value = machine.Dereference(machine.HeapAt(option.Index + 1));
            var name = machine.Symbols.AtomName(functor.NameAtom);
            if (name != "force")
            {
                throw PrologErrors.Domain(machine, "close_option", option);
            }

            if (value.Tag == CellTag.Reference)
            {
                throw PrologErrors.Instantiation(machine);
            }

            var atom = value.Tag == CellTag.Atom ? machine.Symbols.AtomName(value.Index) : string.Empty;
            if (atom is not ("true" or "false"))
            {
                throw PrologErrors.Domain(machine, "close_option", option);
            }

            force = atom == "true";
        }

        return force;
    }

    private static bool TryEofAction(string atom, out PrologStream.EofAction action)
    {
        action = atom switch
        {
            "error" => PrologStream.EofAction.Error,
            "eof_code" => PrologStream.EofAction.EofCode,
            "reset" => PrologStream.EofAction.Reset,
            _ => default,
        };

        return atom is "error" or "eof_code" or "reset";
    }

    /// <summary>Resolves a stream argument for an operation that does not care about its direction.</summary>
    private static PrologStream ResolveEither(Machine machine, int index)
    {
        var cell = machine.Argument(index);

        if (cell.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        var stream = cell.Tag switch
        {
            CellTag.Atom => machine.Streams.ByAlias(machine.Symbols.AtomName(cell.Index)),
            CellTag.Structure when TryStreamHandle(machine, cell, out var id) => machine.Streams.ById(id),
            CellTag.Structure => throw PrologErrors.Domain(machine, "stream_or_alias", cell),
            _ => throw PrologErrors.Domain(machine, "stream_or_alias", cell),
        };

        return stream ?? throw Existence(machine, "stream", cell);
    }

    private static bool Current(Machine machine, bool input)
    {
        var pattern = machine.Argument(0);
        if (pattern.Tag != CellTag.Reference)
        {
            if (!TryStreamHandle(machine, pattern, out var id) || machine.Streams.ById(id) is null)
            {
                throw PrologErrors.Domain(machine, "stream", pattern);
            }
        }

        var stream = input ? machine.Streams.CurrentInput : machine.Streams.CurrentOutput;
        return machine.Unify(pattern, StreamTerm(machine, stream));
    }

    private static bool Set(Machine machine, bool input)
    {
        var stream = Resolve(machine, 0, input, expectedType: null);

        if (input)
        {
            machine.Streams.CurrentInput = stream;
        }
        else
        {
            machine.Streams.CurrentOutput = stream;
        }

        return true;
    }

    private static bool CurrentStream(Machine machine, long state)
    {
        var pattern = machine.Argument(0);
        if (pattern.Tag != CellTag.Reference && !TryStreamHandle(machine, pattern, out _))
        {
            throw PrologErrors.Domain(machine, "stream", pattern);
        }

        for (var id = (int)state; id < machine.Streams.Count; id++)
        {
            var stream = machine.Streams.ById(id);
            if (stream is null)
            {
                continue;
            }

            var candidate = StreamTerm(machine, stream);
            if (!machine.CanUnify(pattern, candidate))
            {
                continue;
            }

            if (id + 1 < machine.Streams.Count)
            {
                machine.PushRetry(id + 1);
            }

            return machine.Unify(pattern, candidate);
        }

        return false;
    }

    private static bool StreamProperty(Machine machine, long state)
    {
        if (state != 0)
        {
            return StreamPropertySnapshot(machine, Cell.Structure(checked((int)(state - 1))));
        }

        var streamPattern = machine.Argument(0);
        var propertyPattern = machine.Argument(1);
        var selected = ResolvePropertyStream(machine, streamPattern);
        ValidateProperty(machine, propertyPattern);
        if (streamPattern.Tag != CellTag.Reference && selected is null)
        {
            return false;
        }

        List<Cell> solutions = [];
        var pair = machine.Symbols.InternFunctor("-", 2);
        for (var id = 0; id < machine.Streams.Count; id++)
        {
            var stream = machine.Streams.ById(id);
            if (stream is null || (selected is not null && !ReferenceEquals(selected, stream)))
            {
                continue;
            }

            for (var property = 0; property < 9; property++)
            {
                if (
                    PropertySelected(machine, propertyPattern, property)
                    && TryProperty(machine, stream, property, out var candidateProperty)
                )
                {
                    var streamTerm = StreamTerm(machine, stream);
                    solutions.Add(machine.CreateStructure(pair, [streamTerm, candidateProperty]));
                }
            }
        }

        if (solutions.Count == 0)
        {
            return false;
        }

        // Retry choice points protect the complete snapshot on the heap. Its lifetime then follows
        // ordinary backtracking and reset, including nested enumeration, exceptions, and cuts.
        var snapshot = machine.CreateList([.. solutions], Cell.Atom(machine.Symbols.EmptyList));
        return StreamPropertySnapshot(machine, snapshot);
    }

    private static bool StreamPropertySnapshot(Machine machine, Cell remaining)
    {
        var streamPattern = machine.Argument(0);
        var propertyPattern = machine.Argument(1);
        while (!TermList.IsEmpty(machine, remaining))
        {
            var solution = machine.HeapAt(remaining.Index + 1);
            remaining = machine.HeapAt(remaining.Index + 2);
            Cell pattern;
            Cell candidate;
            if (streamPattern.Tag == CellTag.Reference)
            {
                var pair = machine.Symbols.InternFunctor("-", 2);
                pattern = machine.CreateStructure(pair, [streamPattern, propertyPattern]);
                candidate = solution;
            }
            else
            {
                pattern = propertyPattern;
                candidate = machine.HeapAt(solution.Index + 2);
            }

            if (!machine.CanUnify(pattern, candidate))
            {
                continue;
            }

            if (!TermList.IsEmpty(machine, remaining))
            {
                // Zero denotes the initial call; retry states contain a list address plus one.
                machine.PushRetry((long)remaining.Index + 1);
            }

            return machine.Unify(pattern, candidate);
        }

        return false;
    }

    private static PrologStream? ResolvePropertyStream(Machine machine, Cell stream)
    {
        if (stream.Tag == CellTag.Reference)
        {
            return null;
        }

        if (stream.Tag == CellTag.Atom)
        {
            return machine.Streams.ByAlias(machine.Symbols.AtomName(stream.Index))
                ?? throw PrologErrors.Domain(machine, "stream", stream);
        }

        if (!TryStreamHandle(machine, stream, out var id))
        {
            throw PrologErrors.Domain(machine, "stream", stream);
        }

        return machine.Streams.ById(id);
    }

    private static bool TryStreamHandle(Machine machine, Cell cell, out int id)
    {
        id = -1;
        if (cell.Tag != CellTag.Structure)
        {
            return false;
        }

        var functor = machine.Symbols.GetFunctor(machine.HeapAt(cell.Index).Index);
        if (machine.Symbols.AtomName(functor.NameAtom) != StreamFunctor || functor.Arity != 1)
        {
            return false;
        }

        var argument = machine.Dereference(machine.HeapAt(cell.Index + 1));
        if (argument.Tag != CellTag.Integer || argument.Integer < 0 || argument.Integer > int.MaxValue)
        {
            return false;
        }

        id = (int)argument.Integer;
        return true;
    }

    private static void ValidateProperty(Machine machine, Cell property)
    {
        if (property.Tag == CellTag.Reference || IsDirectionProperty(machine, property))
        {
            return;
        }

        if (property.Tag != CellTag.Structure)
        {
            throw PrologErrors.Domain(machine, "stream_property", property);
        }

        var functor = machine.Symbols.GetFunctor(machine.HeapAt(property.Index).Index);
        var name = machine.Symbols.AtomName(functor.NameAtom);
        if (
            functor.Arity != 1
            || name
                is not (
                    "file_name"
                    or "mode"
                    or "alias"
                    or "type"
                    or "reposition"
                    or "eof_action"
                    or "end_of_stream"
                    or "position"
                )
        )
        {
            throw PrologErrors.Domain(machine, "stream_property", property);
        }

        var value = machine.Dereference(machine.HeapAt(property.Index + 1));
        if (name == "position")
        {
            if (value.Tag != CellTag.Reference && !TryReadPosition(machine, value, out _))
            {
                throw PrologErrors.Domain(machine, "stream_property", property);
            }

            return;
        }

        if (value.Tag is not (CellTag.Reference or CellTag.Atom))
        {
            throw PrologErrors.Domain(machine, "stream_property", property);
        }
    }

    private static bool IsDirectionProperty(Machine machine, Cell property) =>
        property.Tag == CellTag.Atom && machine.Symbols.AtomName(property.Index) is "input" or "output";

    private static bool PropertySelected(Machine machine, Cell pattern, int property)
    {
        if (pattern.Tag == CellTag.Reference)
        {
            return true;
        }

        if (IsDirectionProperty(machine, pattern))
        {
            return property == 2;
        }

        var functor = machine.Symbols.GetFunctor(machine.HeapAt(pattern.Index).Index);
        var name = machine.Symbols.AtomName(functor.NameAtom);
        return name switch
        {
            "file_name" => property == 0,
            "mode" => property == 1,
            "alias" => property == 3,
            "type" => property == 4,
            "reposition" => property == 5,
            "eof_action" => property == 6,
            "end_of_stream" => property == 7,
            _ => property == 8,
        };
    }

    private static bool TryProperty(Machine machine, PrologStream stream, int property, out Cell candidate)
    {
        candidate = default;
        switch (property)
        {
            case 0 when stream.HasFileName:
                candidate = UnaryProperty(machine, "file_name", stream.Name);
                return true;
            case 1:
                candidate = UnaryProperty(machine, "mode", stream.Mode);
                return true;
            case 2:
                candidate = Cell.Atom(machine.Symbols.InternAtom(stream.IsInput ? "input" : "output"));
                return true;
            case 3 when stream.Alias is not null:
                candidate = UnaryProperty(machine, "alias", stream.Alias);
                return true;
            case 4:
                candidate = UnaryProperty(machine, "type", stream.Type);
                return true;
            case 5:
                candidate = UnaryProperty(machine, "reposition", stream.Reposition ? "true" : "false");
                return true;
            case 6:
                candidate = UnaryProperty(machine, "eof_action", EofActionName(stream.EndOfFileAction));
                return true;
            case 7 when stream.IsInput:
                candidate = UnaryProperty(machine, "end_of_stream", EndStateName(ObserveEnd(machine, stream)));
                return true;
            case 8 when TryGetPosition(machine, stream, out var position):
                candidate = PositionProperty(machine, position);
                return true;
            default:
                return false;
        }
    }

    private static Cell UnaryProperty(Machine machine, string name, string value) =>
        machine.CreateStructure(machine.Symbols.InternFunctor(name, 1), [Cell.Atom(machine.Symbols.InternAtom(value))]);

    private static Cell PositionProperty(Machine machine, long position) =>
        machine.CreateStructure(machine.Symbols.InternFunctor("position", 1), [PositionTerm(machine, position)]);

    private static Cell PositionTerm(Machine machine, long position) =>
        machine.CreateStructure(
            machine.Symbols.InternFunctor("$stream_position", 4),
            [Cell.Integer60(position), Cell.Integer60(0), Cell.Integer60(0), Cell.Integer60(0)]
        );

    private static string EndStateName(PrologStream.EndState state) =>
        state switch
        {
            PrologStream.EndState.At => "at",
            PrologStream.EndState.Past => "past",
            _ => "not",
        };

    private static string EofActionName(PrologStream.EofAction action) =>
        action switch
        {
            PrologStream.EofAction.Error => "error",
            PrologStream.EofAction.Reset => "reset",
            _ => "eof_code",
        };

    private static bool Read(Machine machine, int stream, int term, int options, ModuleDefinition? context = null)
    {
        ValidateExplicitStreamInstantiation(machine, stream);
        InspectedOptionList? inspectedOptions = options < 0 ? null : InspectOptionList(machine, options);
        ValidateExplicitStreamDomain(machine, stream);
        var readOptions = inspectedOptions is null
            ? []
            : ReadReadOptions(machine, RequireProperOptionList(machine, inspectedOptions.Value));
        var source = Resolve(machine, stream, input: true);
        PrepareInput(machine, source, stream);
        var compiler =
            machine.Program.RuntimeCompiler ?? throw new PrologException("Reading a term needs a compiler to parse it.");

        bool read;
        Cell value;
        Cell names;
        Cell variables;
        Cell singletons;
        try
        {
            read = context is null
                ? compiler.TryReadTerm(
                    machine,
                    source.Reader!,
                    ref source.Buffer,
                    out value,
                    out names,
                    out variables,
                    out singletons
                )
                : compiler.TryReadTerm(
                    machine,
                    source.Reader!,
                    ref source.Buffer,
                    context.Operators,
                    context.CharacterConversions,
                    context.Flags,
                    out value,
                    out names,
                    out variables,
                    out singletons
                );
        }
        catch (DecoderFallbackException)
        {
            throw PrologErrors.Representation(machine, "character");
        }
        catch (Exception error) when (IsIoFailure(error))
        {
            throw PrologErrors.System(machine);
        }

        source.RecordInput(read);

        if (!read)
        {
            value = Cell.Atom(machine.Symbols.InternAtom("end_of_file"));
            names = Cell.Atom(machine.Symbols.EmptyList);
            variables = Cell.Atom(machine.Symbols.EmptyList);
            singletons = Cell.Atom(machine.Symbols.EmptyList);
        }

        return machine.Unify(machine.Argument(term), value)
            && ApplyReadOptions(machine, readOptions, names, variables, singletons);
    }

    /// <summary>Validates ISO read options before any input operation can consume a term.</summary>
    private static List<ReadOption> ReadReadOptions(Machine machine, List<Cell> options)
    {
        List<ReadOption> result = [];

        foreach (var element in options)
        {
            var option = machine.Dereference(element);

            if (option.Tag == CellTag.Reference)
            {
                throw PrologErrors.Instantiation(machine);
            }

            if (option.Tag != CellTag.Structure || machine.Symbols.ArityOf(machine.HeapAt(option.Index).Index) != 1)
            {
                throw PrologErrors.Domain(machine, "read_option", option);
            }

            var functor = machine.Symbols.GetFunctor(machine.HeapAt(option.Index).Index);
            var kind = machine.Symbols.AtomName(functor.NameAtom) switch
            {
                "variable_names" => ReadOptionKind.VariableNames,
                "variables" => ReadOptionKind.Variables,
                "singletons" => ReadOptionKind.Singletons,
                _ => throw PrologErrors.Domain(machine, "read_option", option),
            };

            result.Add(new ReadOption(kind, machine.HeapAt(option.Index + 1)));
        }

        return result;
    }

    private static bool ApplyReadOptions(Machine machine, List<ReadOption> options, Cell names, Cell variables, Cell singletons)
    {
        foreach (var option in options)
        {
            var applied = option.Kind switch
            {
                ReadOptionKind.VariableNames => machine.Unify(option.Target, names),
                ReadOptionKind.Variables => machine.Unify(option.Target, variables),
                ReadOptionKind.Singletons => machine.Unify(option.Target, singletons),
                _ => false,
            };

            if (!applied)
            {
                return false;
            }
        }

        return true;
    }

    private readonly record struct ReadOption(ReadOptionKind Kind, Cell Target);

    private enum ReadOptionKind
    {
        VariableNames,
        Variables,
        Singletons,
    }

    private static bool GetChar(Machine machine, int stream, int target, bool consume)
    {
        ValidateExplicitStreamInstantiation(machine, stream);
        var character = machine.Argument(target);
        if (character.Tag != CellTag.Reference)
        {
            var atom = character.Tag == CellTag.Atom ? machine.Symbols.AtomName(character.Index) : null;
            if (atom is null || (!PrologText.IsCharacter(machine, atom) && atom != "end_of_file"))
            {
                throw PrologErrors.Type(machine, "in_character", character);
            }
        }

        var source = Resolve(machine, stream, input: true);
        PrepareInput(machine, source, stream);
        if (machine.Symbols.CodePoints)
        {
            var code = NextCodePoint(machine, source, consume);
            return machine.Unify(
                character,
                Cell.Atom(machine.Symbols.InternAtom(code < 0 ? "end_of_file" : PrologText.CharacterOf(code)))
            );
        }

        var reader = source.Reader!;

        // Whatever a term read left behind has to be consumed before the reader itself is touched.
        if (source.Buffer.Length > 0)
        {
            var buffered = source.Buffer[0];
            if (consume)
            {
                source.Buffer = source.Buffer[1..];
                source.RecordInput(read: true);
            }

            return machine.Unify(character, Character(machine, buffered));
        }

        var next = GuardIo(machine, () => consume ? reader.Read() : reader.Peek());
        if (consume)
        {
            source.RecordInput(next >= 0);
        }

        return machine.Unify(
            character,
            next < 0 ? Cell.Atom(machine.Symbols.InternAtom("end_of_file")) : Character(machine, (char)next)
        );
    }

    private static Cell Character(Machine machine, char value) => Cell.Atom(machine.Symbols.InternAtom(value.ToString()));

    /// <summary>
    /// The code of the next character of <paramref name="source"/>, or -1 at its end, consuming the
    /// character when <paramref name="consume"/> is set. A surrogate pair is one character: when its
    /// first half is next, the second is moved into the lookahead buffer, so a peek sees the whole
    /// character and a later read or term read still finds it. A stray surrogate, which only a host
    /// reader can supply, reads as U+FFFD.
    /// </summary>
    private static int NextCodePoint(Machine machine, PrologStream source, bool consume)
    {
        if (source.Buffer.Length == 0)
        {
            var first = GuardIo(machine, () => source.Reader!.Read());
            if (first < 0)
            {
                if (consume)
                {
                    source.RecordInput(read: false);
                }

                return -1;
            }

            source.Buffer = ((char)first).ToString();
        }

        if (source.Buffer.Length == 1 && char.IsHighSurrogate(source.Buffer[0]))
        {
            var second = GuardIo(machine, () => source.Reader!.Read());
            if (second >= 0)
            {
                source.Buffer += (char)second;
            }
        }

        var width = CodePointText.IsPairAt(source.Buffer, 0) ? 2 : 1;
        var code =
            width == 2 ? char.ConvertToUtf32(source.Buffer[0], source.Buffer[1])
            : char.IsSurrogate(source.Buffer[0]) ? 0xFFFD
            : source.Buffer[0];

        if (consume)
        {
            source.Buffer = source.Buffer[width..];
            source.RecordInput(read: true);
        }

        return code;
    }

    private static bool GetCode(Machine machine, int stream, int target, bool consume)
    {
        ValidateExplicitStreamInstantiation(machine, stream);
        var code = machine.Argument(target);

        if (code.Tag is not CellTag.Reference and not CellTag.Integer and not CellTag.BigInteger)
        {
            throw PrologErrors.Type(machine, "integer", code);
        }

        var source = Resolve(machine, stream, input: true);
        PrepareInput(machine, source, stream);
        if (
            code.Tag == CellTag.BigInteger
            || (code.Tag == CellTag.Integer && code.Integer != -1 && !PrologText.IsCode(machine, code.Integer))
        )
        {
            throw PrologErrors.Representation(machine, "in_character_code");
        }

        if (machine.Symbols.CodePoints)
        {
            return machine.Unify(code, Cell.Integer60(NextCodePoint(machine, source, consume)));
        }

        int next;
        if (source.Buffer.Length > 0)
        {
            next = source.Buffer[0];
            if (consume)
            {
                source.Buffer = source.Buffer[1..];
                source.RecordInput(read: true);
            }
        }
        else
        {
            next = GuardIo(machine, () => consume ? source.Reader!.Read() : source.Reader!.Peek());
        }

        if (consume)
        {
            source.RecordInput(next >= 0);
        }

        return machine.Unify(code, Cell.Integer60(next));
    }

    private static bool PutChar(Machine machine, int stream, int source)
    {
        ValidateExplicitStreamInstantiation(machine, stream);
        var character = machine.Argument(source);

        if (character.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        var text =
            character.Tag == CellTag.Atom
                ? machine.Symbols.AtomName(character.Index)
                : throw PrologErrors.Type(machine, "character", character);

        if (!PrologText.IsCharacter(machine, text))
        {
            throw PrologErrors.Type(machine, "character", character);
        }

        var target = Resolve(machine, stream, input: false);
        GuardIo(machine, () => target.Writer!.Write(text));
        return true;
    }

    private static bool PutCode(Machine machine, int stream, int source)
    {
        ValidateExplicitStreamInstantiation(machine, stream);
        var code = machine.Argument(source);

        if (code.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (code.Tag is not (CellTag.Integer or CellTag.BigInteger))
        {
            throw PrologErrors.Type(machine, "integer", code);
        }

        var target = Resolve(machine, stream, input: false);
        if (code.Tag == CellTag.BigInteger || !PrologText.IsCode(machine, code.Integer))
        {
            throw PrologErrors.Representation(machine, "character_code");
        }

        GuardIo(machine, () => target.Writer!.Write(PrologText.CharacterOf(code.Integer)));
        return true;
    }

    private static bool GetByte(Machine machine, int stream, int target, bool consume)
    {
        ValidateExplicitStreamInstantiation(machine, stream);
        var code = machine.Argument(target);

        if (code.Tag != CellTag.Reference && (code.Tag != CellTag.Integer || code.Integer is < -1 or > byte.MaxValue))
        {
            throw PrologErrors.Type(machine, "in_byte", code);
        }

        var source = Resolve(machine, stream, input: true, expectedType: "binary");
        PrepareInput(machine, source, stream);
        int next;
        if (consume)
        {
            next = GuardIo(machine, source.ReadByte);
            source.RecordInput(next >= 0);
        }
        else
        {
            next = GuardIo(machine, source.PeekByte);
        }

        return machine.Unify(code, Cell.Integer60(next));
    }

    private static bool PutByte(Machine machine, int stream, int source)
    {
        ValidateExplicitStreamInstantiation(machine, stream);
        var code = machine.Argument(source);

        if (code.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (code.Tag != CellTag.Integer || code.Integer is < 0 or > byte.MaxValue)
        {
            throw PrologErrors.Type(machine, "byte", code);
        }

        var target = Resolve(machine, stream, input: false, expectedType: "binary");
        GuardIo(machine, () => target.BinaryStream!.WriteByte((byte)code.Integer));
        return true;
    }

    private static bool AtEnd(Machine machine, int stream)
    {
        var source = stream < 0 ? machine.Streams.CurrentInput : ResolveEither(machine, stream);
        return source.IsInput && ObserveEnd(machine, source) != PrologStream.EndState.Not;
    }

    private static void PrepareInput(Machine machine, PrologStream source, int index)
    {
        if (!source.IsPastEnd)
        {
            return;
        }

        switch (source.EndOfFileAction)
        {
            case PrologStream.EofAction.Error:
                throw PrologErrors.Permission(machine, "input", "past_end_of_stream", StreamCulprit(machine, index, source));
            case PrologStream.EofAction.Reset:
                source.ResetEnd();
                break;
        }
    }

    private static bool SetStreamPosition(Machine machine)
    {
        ValidateExplicitStreamInstantiation(machine, 0);
        var positionTerm = machine.Argument(1);
        if (positionTerm.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        ValidateExplicitStreamDomain(machine, 0);
        if (!TryReadPosition(machine, positionTerm, out var position))
        {
            throw PrologErrors.Domain(machine, "stream_position", positionTerm);
        }

        var stream = ResolveEither(machine, 0);
        if (!stream.Reposition)
        {
            throw PrologErrors.Permission(machine, "reposition", "stream", machine.Argument(0));
        }

        if (!GuardIo(machine, () => stream.TrySetPosition(position)))
        {
            throw PrologErrors.Domain(machine, "stream_position", positionTerm);
        }

        return true;
    }

    private static bool TryReadPosition(Machine machine, Cell term, out long position)
    {
        position = 0;
        if (term.Tag != CellTag.Structure)
        {
            return false;
        }

        var functor = machine.Symbols.GetFunctor(machine.HeapAt(term.Index).Index);
        if (machine.Symbols.AtomName(functor.NameAtom) != "$stream_position" || functor.Arity != 4)
        {
            return false;
        }

        for (var index = 1; index <= 4; index++)
        {
            var field = machine.Dereference(machine.HeapAt(term.Index + index));
            if (field.Tag != CellTag.Integer || field.Integer < 0)
            {
                return false;
            }

            if (index == 1)
            {
                position = field.Integer;
            }
        }

        return true;
    }

    private static bool WriteText(Machine machine, int stream, string text)
    {
        var target = Resolve(machine, stream, input: false);
        GuardIo(machine, () => target.Writer!.Write(text));
        return true;
    }

    private static bool WriteTerm(
        Machine machine,
        int stream,
        int term,
        bool quoted,
        bool ignoreOperators,
        bool numberVariables,
        OperatorTable? operators = null
    )
    {
        var target = Resolve(machine, stream, input: false);
        GuardIo(
            machine,
            () =>
                TermWriter.Write(
                    machine,
                    machine.Argument(term),
                    target.Writer!,
                    quoted,
                    ignoreOperators,
                    numberVariables,
                    operators
                )
        );
        return true;
    }

    private static bool WriteTermOptions(Machine machine, int stream, int term, int options, OperatorTable? operators = null)
    {
        ValidateExplicitStreamInstantiation(machine, stream);
        var optionElements = RequireProperOptionList(machine, InspectOptionList(machine, options));
        ValidateExplicitStreamDomain(machine, stream);
        var selected = ReadWriteOptions(machine, optionElements);
        var target = Resolve(machine, stream, input: false);
        GuardIo(
            machine,
            () =>
                TermWriter.WriteWithVariableNames(
                    machine,
                    machine.Argument(term),
                    target.Writer!,
                    selected.Quoted,
                    selected.IgnoreOperators,
                    selected.NumberVariables,
                    selected.VariableNames,
                    operators,
                    selected.SpacingNextArgument
                )
        );
        return true;
    }

    private static ModuleDefinition Context(Machine machine, int argument)
    {
        var module = machine.Argument(argument);
        if (module.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (module.Tag != CellTag.Atom)
        {
            throw PrologErrors.Type(machine, "atom", module);
        }

        var name = machine.Symbols.AtomName(module.Index);
        return machine.Program.Modules.TryGet(name, out var definition)
            ? definition!
            : throw PrologErrors.Existence(machine, "module", module);
    }

    private static WriteOptions ReadWriteOptions(Machine machine, List<Cell> options)
    {
        var selected = new WriteOptions();

        foreach (var element in options)
        {
            var option = machine.Dereference(element);
            if (option.Tag == CellTag.Reference)
            {
                throw PrologErrors.Instantiation(machine);
            }

            if (option.Tag != CellTag.Structure || machine.Symbols.ArityOf(machine.HeapAt(option.Index).Index) != 1)
            {
                throw PrologErrors.Domain(machine, "write_option", option);
            }

            var functor = machine.Symbols.GetFunctor(machine.HeapAt(option.Index).Index);
            var name = machine.Symbols.AtomName(functor.NameAtom);
            var value = machine.Dereference(machine.HeapAt(option.Index + 1));

            if (name == "variable_names")
            {
                selected = selected with { Names = ReadVariableNames(machine, option, value) };
                continue;
            }

            if (name == "spacing")
            {
                if (machine.Program.LanguageMode == PrologLanguageMode.StrictIso)
                {
                    throw PrologErrors.Domain(machine, "write_option", option);
                }

                if (value.Tag == CellTag.Reference)
                {
                    throw PrologErrors.Instantiation(machine);
                }

                var mode = value.Tag == CellTag.Atom ? machine.Symbols.AtomName(value.Index) : string.Empty;
                if (mode is not ("standard" or "next_argument"))
                {
                    throw PrologErrors.Domain(machine, "write_option", option);
                }

                selected = selected with { SpacingNextArgument = mode == "next_argument" };
                continue;
            }

            if (name is not ("quoted" or "ignore_ops" or "numbervars"))
            {
                throw PrologErrors.Domain(machine, "write_option", option);
            }

            if (value.Tag == CellTag.Reference)
            {
                throw PrologErrors.Instantiation(machine);
            }

            var atom = value.Tag == CellTag.Atom ? machine.Symbols.AtomName(value.Index) : string.Empty;
            if (atom is not ("true" or "false"))
            {
                throw PrologErrors.Domain(machine, "write_option", option);
            }

            var enabled = atom == "true";
            selected = name switch
            {
                "quoted" => selected with { Quoted = enabled },
                "ignore_ops" => selected with { IgnoreOperators = enabled },
                "numbervars" => selected with { NumberVariables = enabled },
                _ => throw PrologErrors.Domain(machine, "write_option", option),
            };
        }

        return selected;
    }

    private static List<TermWriter.NamedVariable> ReadVariableNames(Machine machine, Cell option, Cell names)
    {
        if (names.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        List<Cell> elements = [];
        var tail = TermList.Read(machine, names, elements);
        if (tail.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (!TermList.IsEmpty(machine, tail))
        {
            throw PrologErrors.Domain(machine, "write_option", option);
        }

        List<TermWriter.NamedVariable> result = [];
        foreach (var element in elements)
        {
            var pair = machine.Dereference(element);
            if (pair.Tag == CellTag.Reference)
            {
                throw PrologErrors.Instantiation(machine);
            }

            if (pair.Tag != CellTag.Structure)
            {
                throw PrologErrors.Domain(machine, "write_option", option);
            }

            var functor = machine.Symbols.GetFunctor(machine.HeapAt(pair.Index).Index);
            if (functor.Arity != 2 || machine.Symbols.AtomName(functor.NameAtom) != "=")
            {
                throw PrologErrors.Domain(machine, "write_option", option);
            }

            var name = machine.Dereference(machine.HeapAt(pair.Index + 1));
            if (name.Tag == CellTag.Reference)
            {
                throw PrologErrors.Instantiation(machine);
            }

            if (name.Tag != CellTag.Atom)
            {
                throw PrologErrors.Domain(machine, "write_option", option);
            }

            result.Add(new TermWriter.NamedVariable(machine.Symbols.AtomName(name.Index), machine.HeapAt(pair.Index + 2)));
        }

        return result;
    }

    private readonly record struct WriteOptions(
        bool Quoted = false,
        bool IgnoreOperators = false,
        bool NumberVariables = false,
        bool SpacingNextArgument = false,
        List<TermWriter.NamedVariable>? Names = null
    )
    {
        internal IReadOnlyList<TermWriter.NamedVariable> VariableNames => Names ?? [];
    }

    /// <summary>
    /// Renders a term to text under a <c>write_term/2</c> option list, for <c>format/2,3</c>'s
    /// <c>~W</c> directive. The option list is validated exactly as <c>write_term/2</c> validates it.
    /// </summary>
    internal static string RenderTermWithOptions(Machine machine, Cell term, Cell options)
    {
        List<Cell> elements = [];
        var tail = TermList.Read(machine, machine.Dereference(options), elements);
        if (tail.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (!TermList.IsEmpty(machine, tail))
        {
            throw PrologErrors.Type(machine, "list", machine.Dereference(options));
        }

        var selected = ReadWriteOptions(machine, elements);
        using var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        TermWriter.WriteWithVariableNames(
            machine,
            term,
            writer,
            selected.Quoted,
            selected.IgnoreOperators,
            selected.NumberVariables,
            selected.VariableNames,
            operators: null,
            selected.SpacingNextArgument
        );
        return writer.ToString();
    }

    private static bool WriteLine(Machine machine)
    {
        var target = Resolve(machine, index: -1, input: false);
        GuardIo(
            machine,
            () =>
            {
                TermWriter.Write(machine, machine.Argument(0), target.Writer!, numberVariables: true);
                target.Writer!.Write('\n');
            }
        );
        return true;
    }

    /// <summary>Writes text to the current text output with catchable I/O errors.</summary>
    internal static void WriteCurrentText(Machine machine, string text)
    {
        var target = Resolve(machine, index: -1, input: false);
        GuardIo(machine, () => target.Writer!.Write(text));
    }

    /// <summary>Writes text to the output stream or alias named by argument <paramref name="index"/>.</summary>
    internal static void WriteStreamText(Machine machine, int index, string text)
    {
        var target = Resolve(machine, index, input: false);
        GuardIo(machine, () => target.Writer!.Write(text));
    }

    private static bool Flush(Machine machine, int stream)
    {
        var target = Resolve(machine, stream, input: false, expectedType: null);
        if (target.Writer is not null)
        {
            GuardIo(machine, target.Writer.Flush);
        }

        if (target.BinaryStream is not null)
        {
            GuardIo(machine, target.BinaryStream.Flush);
        }

        return true;
    }

    private static PrologStream.EndState ObserveEnd(Machine machine, PrologStream stream) => GuardIo(machine, stream.ObserveEnd);

    private static bool TryGetPosition(Machine machine, PrologStream stream, out long position)
    {
        try
        {
            return stream.TryGetPosition(out position);
        }
        catch (Exception error) when (IsIoFailure(error))
        {
            throw PrologErrors.System(machine);
        }
    }

    private static T GuardIo<T>(Machine machine, Func<T> operation)
    {
        try
        {
            return operation();
        }
        catch (DecoderFallbackException)
        {
            throw PrologErrors.Representation(machine, "character");
        }
        catch (Exception error) when (IsIoFailure(error))
        {
            throw PrologErrors.System(machine);
        }
    }

    private static void GuardIo(Machine machine, Action operation)
    {
        try
        {
            operation();
        }
        catch (DecoderFallbackException)
        {
            throw PrologErrors.Representation(machine, "character");
        }
        catch (Exception error) when (IsIoFailure(error))
        {
            throw PrologErrors.System(machine);
        }
    }

    private static bool IsIoFailure(Exception error) =>
        error is IOException or UnauthorizedAccessException or ObjectDisposedException;

    private static bool ReadFromAtom(Machine machine)
    {
        var text = machine.Argument(0);

        if (text.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (text.Tag != CellTag.Atom)
        {
            throw PrologErrors.Type(machine, "atom", text);
        }

        var readOptions = ReadReadOptions(machine, RequireProperOptionList(machine, InspectOptionList(machine, index: 2)));
        var compiler =
            machine.Program.RuntimeCompiler ?? throw new PrologException("Reading a term needs a compiler to parse it.");

        using var reader = new StringReader(machine.Symbols.AtomName(text.Index));
        var buffer = string.Empty;
        var read = compiler.TryReadTerm(
            machine,
            reader,
            ref buffer,
            out var value,
            out var names,
            out var variables,
            out var singletons
        );

        if (!read)
        {
            value = Cell.Atom(machine.Symbols.InternAtom("end_of_file"));
            names = Cell.Atom(machine.Symbols.EmptyList);
            variables = Cell.Atom(machine.Symbols.EmptyList);
            singletons = Cell.Atom(machine.Symbols.EmptyList);
        }

        return machine.Unify(machine.Argument(1), value) && ApplyReadOptions(machine, readOptions, names, variables, singletons);
    }

    private static bool CaptureBegin(Machine machine)
    {
        machine.Streams.BeginCapture();
        return true;
    }

    /// <summary>
    /// Ends a capture with its text as a string, so text such as <c>[]</c> never passes through an
    /// atom that a text reader would take for the empty list.
    /// </summary>
    private static bool CaptureEnd(Machine machine) =>
        machine.Unify(machine.Argument(0), Cell.String(machine.Symbols.InternAtom(machine.Streams.EndCapture())));
}
