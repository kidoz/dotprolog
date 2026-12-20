using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DotProlog.Runtime;

/// <summary>
/// A loaded program: the instruction stream, the constant pool, and the entry address of every
/// defined predicate. The compiler writes into it and <see cref="Machine"/> executes it. Address
/// zero always holds <see cref="OpCode.Stop"/> so that returning from a top-level goal needs no
/// sentinel check in the dispatch loop.
/// </summary>
public sealed class BytecodeProgram
{
    /// <summary>The address of the instruction that returns control to the host.</summary>
    public const int TopLevelReturnAddress = 0;

    /// <summary>
    /// The address of a <see cref="OpCode.TrustMe"/> followed by a <see cref="OpCode.Fail"/>. A soft
    /// cut retargets a choice point here so that reaching it discards that choice point and keeps
    /// backtracking, without having to remove it from the middle of the stack. The
    /// <see cref="OpCode.TrustMe"/> is what makes this terminate: a bare failure would land on the
    /// same choice point again forever.
    /// </summary>
    public const int PopAndFailAddress = 1;

    /// <summary>The address a dynamic predicate's choice point resumes at to try its next clause.</summary>
    public const int NextClauseAddress = 3;

    /// <summary>The address a nondeterministic builtin's choice point resumes at.</summary>
    public const int RedoBuiltinAddress = 4;

    /// <summary>The address an indexed static predicate's choice point resumes at.</summary>
    public const int NextStaticClauseAddress = 5;

    /// <summary>
    /// The address the goals of bound frozen variables return to, which runs again the instruction
    /// that found them pending.
    /// </summary>
    public const int WakeReturnAddress = 6;

    private const int Undefined = -1;

    private int[] _code;
    private Cell[] _constants = new Cell[64];
    private int[] _entryPoints = new int[64];
    private bool[] _userPredicates = new bool[64];
    private int[] _userPredicateFunctorsByBuiltin = [];
    private int _constantCount;
    private readonly ReusableRanges _freeDynamicCode = new();
    private readonly ReusableRanges _freeDynamicConstants = new();
    private readonly Dictionary<int, int> _dynamicTrampolines = [];
    internal bool ReuseDynamicCode { get; set; } = true;

    private readonly Dictionary<int, DynamicPredicate> _dynamicPredicates = [];
    private readonly List<WeakReference<Machine>> _machines = [];
    private readonly List<(int First, int Last)> _retainedGenerations = [];
    private readonly List<DynamicPredicate> _retiredPredicates = [];
    private int _retiredClauses;
    private int _reclamationDebt;

    internal void RegisterMachine(Machine machine)
    {
        if (_machines.Count >= 64)
            _machines.RemoveAll(reference => !reference.TryGetTarget(out var target) || target.IsDisposed);
        _machines.Add(new WeakReference<Machine>(machine));
    }

    internal void NoteRetraction(int count = 1)
    {
        _retiredClauses += count;
        _reclamationDebt += count;
        if (_reclamationDebt >= 64)
            ReclaimDynamicClauses();
    }

    internal bool HasRetiredClauses => _retiredClauses != 0;

    internal void ReclaimDynamicClauses()
    {
        if (_retiredClauses == 0)
            return;
        _reclamationDebt = 0;
        _retainedGenerations.Clear();
        for (var i = _machines.Count - 1; i >= 0; i--)
        {
            if (!_machines[i].TryGetTarget(out var machine) || machine.IsDisposed)
                _machines.RemoveAt(i);
            else if (machine.RetainedGenerations is { } generations)
                _retainedGenerations.Add(generations);
            else
                machine.ReleaseDynamicCursors();
        }
        // Aliases share one list; a second visit merely finds no additional dead clauses.
        foreach (var predicate in _dynamicPredicates.Values)
            _retiredClauses -= predicate.Reclaim(this);
        for (var i = _retiredPredicates.Count - 1; i >= 0; i--)
        {
            var predicate = _retiredPredicates[i];
            _retiredClauses -= predicate.Reclaim(this);
            if (predicate.First is null)
                _retiredPredicates.RemoveAt(i);
        }
    }

    // The clause lifetime excludes its death generation. Each call protects
    // both endpoints, including code entered before an update within that call.
    internal bool IsRetained(DynamicClause clause)
    {
        foreach (var (first, last) in _retainedGenerations)
            if (clause.Birth <= last && clause.Death > first)
                return true;
        return false;
    }

    private readonly Dictionary<int, HashSet<int>> _staticAliases = [];
    private readonly Dictionary<int, int> _staticAliasTargets = [];
    private readonly List<(CompiledPredicateBlock Block, CompiledProgram Program)> _compiledBlocks = [];
    private readonly List<StaticClauseIndex> _staticIndexes = [];
    private const int BucketThreshold = 32;
    private StaticClauseIndex?[]? _recentReloadIndexes;
    private int[] _reloadAddresses = [];
    private Cell[] _reloadKeys = [];
    private int _reloadUsed;

    /// <summary>
    /// The modes a program may be built in. This is an allowlist rather than an
    /// <see cref="Enum.IsDefined{TEnum}(TEnum)"/> check on purpose: adding a mode has to be a
    /// deliberate act here, because a mode also has to be given its initial flag values below.
    /// </summary>
    private static readonly PrologLanguageMode[] SupportedLanguageModes =
    [
        PrologLanguageMode.Modern,
        PrologLanguageMode.StrictIso,
    ];

    /// <summary>Creates an empty modern-mode program with its own symbol table and builtin registry.</summary>
    public BytecodeProgram()
        : this(PrologLanguageMode.Modern) { }

    /// <summary>
    /// Creates an empty program in <paramref name="languageMode"/>, with
    /// <paramref name="flagOverrides"/> layered over the mode's initial flag values.
    /// </summary>
    public BytecodeProgram(PrologLanguageMode languageMode, PrologFlagOverrides? flagOverrides = null)
        : this(languageMode, flagOverrides, initialCode: null) { }

    // The caller supplies exclusive storage for the program's lifetime. Growth
    // replaces the array, so a temporary owner must keep the original reference.
    internal BytecodeProgram(PrologLanguageMode languageMode, PrologFlagOverrides? flagOverrides, int[]? initialCode)
    {
        if (Array.IndexOf(SupportedLanguageModes, languageMode) < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(languageMode), languageMode, "Unknown Prolog language mode.");
        }

        if (languageMode == PrologLanguageMode.StrictIso && flagOverrides?.DoubleQuotes == DoubleQuotesMode.String)
        {
            throw new ArgumentException(
                "double_quotes=string is a non-ISO setting and is not available in strict ISO mode.",
                nameof(flagOverrides)
            );
        }

        LanguageMode = languageMode;
        _rootReaderState = new ModuleReaderState(
            new OperatorTable(includeExtensions: languageMode != PrologLanguageMode.StrictIso),
            new(),
            new()
        );
        SourceReaderState = _rootReaderState;
        InitialDoubleQuotes = flagOverrides?.DoubleQuotes ?? DoubleQuotesMode.Chars;
        Flags.DoubleQuotes = InitialDoubleQuotes;
        Flags.RationalLiterals = languageMode != PrologLanguageMode.StrictIso;
        Flags.CodePointCharacters = true;
        Flags.IsoReading = languageMode == PrologLanguageMode.StrictIso;
        Flags.DigitSeparators = languageMode != PrologLanguageMode.StrictIso;
        Symbols = new SymbolTable(Flags.CodePointCharacters);
        Builtins = new BuiltinRegistry(this);
        Array.Fill(_entryPoints, Undefined);
        _code = initialCode ?? new int[1024];
        _code[TopLevelReturnAddress] = (int)OpCode.Stop;
        _code[PopAndFailAddress] = (int)OpCode.TrustMe;
        _code[PopAndFailAddress + 1] = (int)OpCode.Fail;
        _code[NextClauseAddress] = (int)OpCode.NextClause;
        _code[RedoBuiltinAddress] = (int)OpCode.RedoBuiltin;
        _code[NextStaticClauseAddress] = (int)OpCode.NextStaticClause;
        _code[WakeReturnAddress] = (int)OpCode.WakeReturn;
        CodeLength = 7;
    }

    /// <summary>The immutable language profile selected before source preparation.</summary>
    public PrologLanguageMode LanguageMode { get; }

    /// <summary>
    /// The value <c>double_quotes</c> was seeded with before any source was read. Source text and
    /// <c>set_prolog_flag/2</c> move the live flag away from it; this records where it started.
    /// </summary>
    public DoubleQuotesMode InitialDoubleQuotes { get; }

    /// <summary>
    /// Whether the loader dispatches multi-clause static predicates through a first-argument
    /// clause index. Reference benchmark paths can turn it off to retain try/retry/trust chains.
    /// </summary>
    internal bool EmitFirstArgumentIndexing { get; set; } = true;

    /// <summary>The atoms, functors, and floats this program refers to.</summary>
    public SymbolTable Symbols { get; }

    /// <summary>The native predicates this program may call.</summary>
    public BuiltinRegistry Builtins { get; }

    /// <summary>The ISO execution flags in force for this program.</summary>
    public PrologFlags Flags => SourceReaderState.Flags;

    /// <summary>The ISO input-character mappings owned by this program.</summary>
    public CharacterConversionTable CharacterConversions => SourceReaderState.CharacterConversions;

    /// <summary>The ISO module interfaces, visibility rules, and predicate properties.</summary>
    public ModuleCatalog Modules { get; } = new();

    // The loader temporarily installs body state in the program while preparing source.
    // Only an explicit user interface owns a separate reader state at execution time.
    private readonly ModuleReaderState _rootReaderState;
    internal ModuleReaderState SourceReaderState { get; set; }
    internal ModuleReaderState UserReaderState => Modules.User.InterfacePrepared ? Modules.User.ReaderState : _rootReaderState;

    internal UnknownProcedureAction UnknownAction(int functorId)
    {
        var name = Symbols.AtomName(Symbols.GetFunctor(functorId).NameAtom);
        return
            ModuleProcedureName.TryDecode(name, out var module, out _)
            && module != "user"
            && Modules.TryGet(module, out var definition)
            ? definition!.Flags.Unknown
            : UserReaderState.Flags.Unknown;
    }

    /// <summary>
    /// The operators in force. Reading and writing share one table, so an <c>op/3</c> run at any
    /// point changes how later text is both parsed and printed.
    /// </summary>
    public OperatorTable Operators => SourceReaderState.Operators;

    /// <summary>
    /// Length of the bytecode address space and address of the next append. Private dynamic-clause
    /// ranges may be reused or released from its tail; pinned code addresses remain stable.
    /// </summary>
    public int CodeLength { get; private set; }

    /// <summary>Constant-pool slots below the current append position, including reusable gaps.</summary>
    public int ConstantCount => _constantCount;

    internal int[] Code => _code;

    internal Cell[] Constants => _constants;

    // Captured after compiling the fixed libraries, before applying extension visibility.
    // Only compiler-owned, immutable clause indexes can be referenced by multiple programs.
    internal sealed class LibraryImage(BytecodeProgram source)
    {
        private readonly SymbolTable.LibrarySymbols _symbols = new(source.Symbols);
        private readonly Array _code = CaptureCode(source._code.AsSpan(0, source.CodeLength));
        private readonly Cell[] _constants = source._constants[..source.ConstantCount];
        private readonly int[] _entries = [.. source._entryPoints];
        private readonly StaticClauseIndex[] _indexes = [.. source._staticIndexes];
        private readonly int _indexCapacity = source._staticIndexes.Capacity;
        private readonly ModulePredicateIndicator[] _definitions = CaptureDefinitions(source.Modules.User);

        private static ModulePredicateIndicator[] CaptureDefinitions(ModuleDefinition user)
        {
            var definitions = new ModulePredicateIndicator[user.Predicates.Count];
            var count = 0;
            foreach (var predicate in user.Predicates)
                if (predicate.Defined)
                    definitions[count++] = predicate.Indicator;
            Array.Resize(ref definitions, count);
            return definitions;
        }

        // Only the private cache uses narrower words. Preserve full-width operands
        // if the bundled code grows beyond the compact range.
        private static Array CaptureCode(ReadOnlySpan<int> words)
        {
            if (words.ContainsAnyExceptInRange((int)short.MinValue, (int)short.MaxValue))
                return words.ToArray();

            var compact = new short[words.Length];
            for (var i = 0; i < words.Length; i++)
                compact[i] = (short)words[i];
            return compact;
        }

        private void CopyCode(int[] destination)
        {
            if (_code is int[] full)
            {
                full.CopyTo(destination, 0);
                return;
            }

            var compact = (short[])_code;
            var i = 0;
            if (Vector.IsHardwareAccelerated)
            {
                for (; i <= compact.Length - Vector<short>.Count; i += Vector<short>.Count)
                {
                    Vector.Widen(new Vector<short>(compact, i), out var lower, out var upper);
                    lower.CopyTo(destination, i);
                    upper.CopyTo(destination, i + Vector<int>.Count);
                }
            }
            for (; i < compact.Length; i++)
                destination[i] = compact[i];
        }

        internal void Install(BytecodeProgram target)
        {
            _symbols.Install(target.Symbols);
            var user = target.Modules.User;
            user.EnsurePredicateCapacity(_definitions.Length);
            foreach (var indicator in _definitions)
                user.Predicate(indicator).Defined = true;

            if (_code.Length > target._code.Length)
                target.GrowCode(_code.Length);
            CopyCode(target._code);
            target.CodeLength = _code.Length;
            foreach (var constant in _constants)
                target.AddConstant(constant);
            // Preserve space for the first indexed predicate in user code.
            target._staticIndexes.EnsureCapacity(_indexCapacity);
            target._staticIndexes.AddRange(_indexes);
            target.EnsureEntryPoints(_entries.Length);
            for (var id = 0; id < _entries.Length; id++)
                if (_entries[id] != Undefined)
                    target.DefinePredicate(id, _entries[id], userDefined: false);
        }
    }

    /// <summary>Registers a statically generated C# block and returns its machine target.</summary>
    public int RegisterCompiledBlock(CompiledPredicateBlock block, CompiledProgram program)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(program);

        var index = _compiledBlocks.Count;
        _compiledBlocks.Add((block, program));
        return EncodeCompiledTarget(index);
    }

    internal bool ExecuteCompiled(int target, ref Machine.CompiledExecution execution)
    {
        (var block, var program) = _compiledBlocks[DecodeCompiledTarget(target)];
        return block(ref execution, program);
    }

    internal static bool IsCompiledTarget(int target) => target < Undefined;

    private static int EncodeCompiledTarget(int index) => -index - 2;

    private static int DecodeCompiledTarget(int target) => -target - 2;

    /// <summary>Records that <paramref name="functorId"/> is defined at <paramref name="address"/>.</summary>
    /// <param name="functorId">Functor identifier of the predicate.</param>
    /// <param name="address">Entry address in the instruction stream.</param>
    /// <param name="userDefined">
    /// Whether the definition came from user source. Internal bytecode predicates pass
    /// <see langword="false"/> so ISO predicate enumeration does not expose them.
    /// </param>
    public void DefinePredicate(int functorId, int address, bool userDefined = true)
    {
        if (_staticAliasTargets.Remove(functorId, out var previousTarget))
        {
            _staticAliases[previousTarget].Remove(functorId);
        }

        SetPredicate(functorId, address, userDefined);

        if (_staticAliases.TryGetValue(functorId, out var aliases))
        {
            foreach (var alias in aliases)
            {
                SetPredicate(alias, address, userDefined);
            }
        }
    }

    // Leave the code in place for suspended calls, but detach any Modern aliases.
    internal void RemoveStaticDefinition(int functorId)
    {
        DefinePredicate(functorId, Undefined, userDefined: false);
        if (_staticAliases.Remove(functorId, out var aliases))
        {
            foreach (var alias in aliases)
                _staticAliasTargets.Remove(alias);
        }
    }

    private void SetPredicate(int functorId, int address, bool userDefined)
    {
        EnsureEntryPoints(functorId + 1);
        _entryPoints[functorId] = address;
        _userPredicates[functorId] = userDefined;

        if (Builtins.TryGetId(functorId, out var builtinId))
        {
            if (builtinId >= _userPredicateFunctorsByBuiltin.Length)
            {
                var previous = _userPredicateFunctorsByBuiltin.Length;
                Array.Resize(ref _userPredicateFunctorsByBuiltin, builtinId + 1);
                Array.Fill(_userPredicateFunctorsByBuiltin, Undefined, previous, builtinId + 1 - previous);
            }

            _userPredicateFunctorsByBuiltin[builtinId] = userDefined ? functorId : Undefined;
        }
    }

    internal bool TryGetUserPredicate(int builtinId, out int functorId)
    {
        functorId = builtinId < _userPredicateFunctorsByBuiltin.Length ? _userPredicateFunctorsByBuiltin[builtinId] : Undefined;
        return functorId != Undefined && IsUserPredicate(functorId);
    }

    /// <summary>Returns the entry address of <paramref name="functorId"/>, or -1 if it is undefined.</summary>
    public int EntryPointOf(int functorId) => (uint)functorId < (uint)_entryPoints.Length ? _entryPoints[functorId] : Undefined;

    internal bool TryGetEntryPoint(int functorId, out int entry)
    {
        entry = EntryPointOf(functorId);
        return entry != Undefined;
    }

    /// <summary>Whether <paramref name="functorId"/> has a definition.</summary>
    public bool IsDefined(int functorId) => EntryPointOf(functorId) != Undefined;

    // Snapshot consecutive functor IDs once for sizing and copying a replacement.
    // Compiled targets can be negative, so only the undefined sentinel separates runs.
    internal readonly ref struct DefinitionRanges
    {
        private const int FirstBlockShift = 4;

        // Leave room for the first block on top of the original 128 words.
        // This keeps the total capacity at 128 plus a power of two.
        internal const int StackCapacity = 128 + (1 << FirstBlockShift);

        // A run takes at most one word per definition. Blocks of 16 through
        // 2^30 words cover any int-indexed table, even with one unused word
        // at the end of each block when a two-word run does not fit.
        [InlineArray(31 - FirstBlockShift)]
        private struct Blocks
        {
            private int[] _first;
        }

        private readonly Blocks _blocks;
        private readonly int _blockCount;

        // Only the last block can have more than one unused word. For earlier
        // blocks a set bit means a two-word run left the final slot unused.
        private readonly uint _shortBlocks;
        private readonly int _lastCount;
        private readonly ReadOnlySpan<int> _prefix;

        internal int DefinitionCount { get; }

        internal DefinitionRanges(BytecodeProgram source, Span<int> buffer)
        {
            var limit = Math.Min(source._entryPoints.Length, source.Symbols.FunctorCount);
            ReadOnlySpan<int> entries = source._entryPoints.AsSpan(0, limit);
            var count = 0;
            var next = 0;
            while (next < entries.Length)
            {
                var gap = entries[next..].IndexOfAnyExcept(Undefined);
                if (gap < 0)
                    break;
                var start = next + gap;
                var end = start + 1;
                if (end < entries.Length && entries[end] != Undefined)
                {
                    var length = entries[end..].IndexOf(Undefined);
                    end = length < 0 ? entries.Length : end + length;
                }
                next = end + 1;

                // A singleton takes one word. A complemented start marks a
                // longer run and is followed by its exclusive end.
                var size = end - start;
                var words = size == 1 ? 1 : 2;
                if (buffer.Length - count < words)
                {
                    // Keep full blocks in order so growth never copies earlier IDs.
                    if (_blockCount == 0)
                        _prefix = buffer[..count];
                    else if (count < buffer.Length)
                        _shortBlocks |= 1u << (_blockCount - 1);

                    var capacity = 1 << (FirstBlockShift + _blockCount);
                    var block = ArrayPool<int>.Shared.Rent(capacity);
                    _blocks[_blockCount++] = block;
                    buffer = block;
                    count = 0;
                }
                buffer[count++] = size == 1 ? start : ~start;
                if (size > 1)
                    buffer[count++] = end;
                DefinitionCount += size;
            }
            if (_blockCount == 0)
                _prefix = buffer[..count];
            else
                _lastCount = count;
        }

        // The enumerator borrows the inline block list from this snapshot.
        [UnscopedRef]
        public Enumerator GetEnumerator() => new(_prefix, _blocks[.._blockCount], _shortBlocks, _lastCount);

        internal ref struct Enumerator(ReadOnlySpan<int> prefix, ReadOnlySpan<int[]> blocks, uint shortBlocks, int lastCount)
        {
            private ReadOnlySpan<int> _words = prefix;
            private ReadOnlySpan<int[]> _remaining = blocks;
            private int _index;
            public (int Start, int End) Current { get; private set; }

            public bool MoveNext()
            {
                if (_index == _words.Length && !NextBlock())
                    return false;
                var first = _words[_index++];
                Current = first < 0 ? (~first, _words[_index++]) : (first, first + 1);
                return true;
            }

            private bool NextBlock()
            {
                if (_remaining.IsEmpty)
                    return false;
                var buffer = _remaining[0];
                _remaining = _remaining[1..];
                var count = _remaining.IsEmpty ? lastCount : buffer.Length - (int)(shortBlocks & 1);
                shortBlocks >>= 1;
                _words = buffer.AsSpan(0, count);
                _index = 0;
                return true;
            }
        }

        public void Dispose()
        {
            for (var i = 0; i < _blockCount; i++)
                ArrayPool<int>.Shared.Return(_blocks[i]);
        }
    }

    // Each slot remembers a block of 32 atom IDs. Eviction can count a name
    // again, but cannot merge names or affect the definition count.
    internal int EstimatePredicateNameCount(ReadOnlySpan<int> builtins, in DefinitionRanges ranges)
    {
        Span<(int Block, uint Bits)> seen = stackalloc (int, uint)[128];
        seen.Clear();
        var names = 0;
        foreach (var id in builtins)
            if (FirstVisit(seen, Symbols.GetFunctor(id).NameAtom))
                names++;

        foreach (var (start, end) in ranges)
            for (var id = start; id < end; id++)
                if (FirstVisit(seen, Symbols.GetFunctor(id).NameAtom))
                    names++;
        return names;

        static bool FirstVisit(Span<(int Block, uint Bits)> seen, int atom)
        {
            var block = atom >> 5;
            ref var slot = ref seen[block & (seen.Length - 1)];
            if (slot.Block != block)
                slot = (block, 0);
            var bit = 1u << (atom & 31);
            if ((slot.Bits & bit) != 0)
                return false;
            slot.Bits |= bit;
            return true;
        }
    }

    /// <summary>Whether <paramref name="functorId"/> names a currently defined user procedure.</summary>
    internal bool IsUserPredicate(int functorId) =>
        functorId >= 0
        && functorId < _userPredicates.Length
        && _userPredicates[functorId]
        && EntryPointOf(functorId) != Undefined;

    /// <summary>Whether a resolved predefined procedure is excluded by the selected strict profile.</summary>
    internal bool IsStrictIsoExtension(int functorId)
    {
        if (LanguageMode != PrologLanguageMode.StrictIso || IsUserPredicate(functorId))
        {
            return false;
        }

        var functor = Symbols.GetFunctor(functorId);
        var name = Symbols.AtomName(functor.NameAtom);
        if (
            IsoLanguageProfile.IsStandardPredicate(name, functor.Arity)
            || (name == "$predicate_property" && functor.Arity == 3)
            || (name == "$current_predicate" && functor.Arity == 2)
            || ((name is "$op" or "$current_op") && functor.Arity == 4)
            || (
                (name is "$char_conversion" or "$current_char_conversion" or "$set_prolog_flag" or "$current_prolog_flag")
                && functor.Arity == 3
            )
            || ((name is "$asserta" or "$assertz" or "$retract" or "$retractall" or "$abolish") && functor.Arity == 2)
            || (name == "$clause" && functor.Arity == 3)
            || ((name is "$write" or "$writeq") && functor.Arity is 2 or 3)
            || (name == "$write_term" && functor.Arity is 3 or 4)
            || (name == "$read" && functor.Arity is 2 or 3)
            || (name == "$read_term" && functor.Arity is 3 or 4)
        )
        {
            return false;
        }

        return Builtins.TryGetId(functorId, out _) || IsDefined(functorId);
    }

    /// <summary>Separates bundled Prolog extensions from source definitions after bootstrap.</summary>
    internal void PrepareLibraryExtensions()
    {
        for (var functorId = 0; functorId < _entryPoints.Length; functorId++)
        {
            if (!IsDefined(functorId) || IsUserPredicate(functorId))
            {
                continue;
            }

            var functor = Symbols.GetFunctor(functorId);
            var name = Symbols.AtomName(functor.NameAtom);
            if (name.Length > 0 && name[0] != '$' && !IsoLanguageProfile.IsStandardPredicate(name, functor.Arity))
            {
                // Bootstrap compiles in user, but its extensions must not block a later import.
                var predicate = Modules.User.Predicate(new(name, functor.Arity));
                predicate.Defined = false;
                if (LanguageMode == PrologLanguageMode.StrictIso)
                {
                    _entryPoints[functorId] = Undefined;
                }
                else
                {
                    predicate.LibraryExtension = true;
                }
            }
        }
    }

    /// <summary>
    /// The current clause generation. A goal snapshots this when it starts, and then sees exactly the
    /// clauses that existed at that moment — the logical update view.
    /// </summary>
    public int Generation { get; private set; }

    /// <summary>Advances the clause generation and returns the new value.</summary>
    public int NextGeneration() => ++Generation;

    /// <summary>The compiler used by <c>assertz/1</c> and <c>consult/1</c>, installed by the host.</summary>
    public IRuntimeCompiler? RuntimeCompiler { get; set; }

    /// <summary>Whether <paramref name="functorId"/> is a dynamic predicate.</summary>
    public bool IsDynamic(int functorId) => _dynamicPredicates.ContainsKey(functorId);

    /// <summary>
    /// Returns the dynamic predicate for <paramref name="functorId"/>, declaring it if necessary.
    /// Declaring emits a one-instruction trampoline and points the predicate's entry at it.
    /// </summary>
    /// <exception cref="PrologException">A static predicate of that name and arity already exists.</exception>
    internal DynamicPredicate DeclareDynamic(int functorId, bool userDefined = true)
    {
        if (_dynamicPredicates.TryGetValue(functorId, out var existing))
        {
            _userPredicates[functorId] |= userDefined;
            return existing;
        }

        if (!IsStrictIsoExtension(functorId) && (IsDefined(functorId) || Builtins.TryGetId(functorId, out _)))
        {
            throw new PrologException($"permission_error(modify, static_procedure, {Symbols.DescribeFunctor(functorId)})");
        }

        if (!_dynamicTrampolines.TryGetValue(functorId, out var trampoline))
        {
            trampoline = Emit(OpCode.EnterDynamic, functorId);
            _dynamicTrampolines.Add(functorId, trampoline);
        }

        var predicate = new DynamicPredicate
        {
            FunctorId = functorId,
            TrampolineAddress = trampoline,
            Arity = Symbols.GetFunctor(functorId).Arity,
        };
        _dynamicPredicates[functorId] = predicate;
        DefinePredicate(functorId, trampoline, userDefined);
        return predicate;
    }

    /// <summary>Declares a dynamic predicate owned by build-time-generated code.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public void DeclareCompiledDynamic(int functorId) => DeclareDynamic(functorId);

    /// <summary>Adds one build-time-generated clause to a dynamic predicate.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public void AddCompiledDynamicClause(int functorId, int codeTarget, Cell[] termCells, int termRoot)
    {
        ArgumentNullException.ThrowIfNull(termCells);
        var predicate = DeclareDynamic(functorId);
        predicate.Append(
            new DynamicClause
            {
                CodeAddress = codeTarget,
                Term = TermBuffer.FromCells(termCells),
                TermRoot = termRoot,
                Birth = Generation,
                IndexKey = ClauseIndexing.ClauseKeyFromBuffer(termCells, termRoot, Symbols.InternFunctor(":-", 2), functorId),
            }
        );
    }

    /// <summary>
    /// Makes <paramref name="alias"/> name the same predicate as <paramref name="target"/>, and
    /// reports whether it did.
    /// </summary>
    /// <remarks>
    /// A module system uses this to give an exported predicate its plain name alongside its
    /// qualified one. A dynamic predicate is aliased by sharing the clause list, not just the entry
    /// address, so that asserting through either name is seen through both.
    /// </remarks>
    public bool AliasPredicate(int alias, int target)
    {
        if (alias == target || IsDefined(alias) || IsDynamic(alias) || !(IsDefined(target) || IsDynamic(target)))
        {
            return false;
        }

        if (_dynamicPredicates.TryGetValue(target, out var dynamic))
        {
            _dynamicPredicates[alias] = dynamic;
        }
        else
        {
            if (!_staticAliases.TryGetValue(target, out var aliases))
            {
                aliases = [];
                _staticAliases[target] = aliases;
            }

            aliases.Add(alias);
            _staticAliasTargets[alias] = target;
        }

        SetPredicate(alias, EntryPointOf(target), IsUserPredicate(target));
        return true;
    }

    /// <summary>Returns the dynamic predicate for <paramref name="functorId"/>, or <see langword="null"/>.</summary>
    internal DynamicPredicate? FindDynamic(int functorId) =>
        _dynamicPredicates.TryGetValue(functorId, out var predicate) ? predicate : null;

    internal IEnumerable<KeyValuePair<int, DynamicPredicate>> DynamicPredicates => _dynamicPredicates;

    /// <summary>
    /// Removes a dynamic predicate and every alias sharing its clause database. Existing calls keep
    /// their saved clause objects, while subsequent lookups see an undefined procedure.
    /// </summary>
    internal bool AbolishDynamic(int functorId)
    {
        if (!_dynamicPredicates.TryGetValue(functorId, out var predicate))
        {
            return false;
        }

        var retired = predicate.Abolish(NextGeneration());
        if (predicate.First is not null)
            _retiredPredicates.Add(predicate);

        List<int> aliases = [];
        foreach ((var alias, var candidate) in _dynamicPredicates)
        {
            if (ReferenceEquals(candidate, predicate))
            {
                aliases.Add(alias);
            }
        }

        foreach (var alias in aliases)
        {
            _dynamicPredicates.Remove(alias);
            _entryPoints[alias] = Undefined;
            _userPredicates[alias] = false;

            // A later body may import this name. Keep the interface available
            // for a new definition, but retire the local procedure with its clauses.
            var functor = Symbols.GetFunctor(alias);
            if (
                ModuleProcedureName.TryDecode(Symbols.AtomName(functor.NameAtom), out var module, out var name)
                && Modules.TryGet(module, out var definition)
                && definition!.TryPredicate(new ModulePredicateIndicator(name, functor.Arity), out var metadata)
                && metadata!.Dynamic
            )
            {
                metadata.Defined = false;
                metadata.Dynamic = false;
                metadata.Multifile = false;
            }
        }

        NoteRetraction(retired);
        return true;
    }

    /// <summary>The clause addresses and first-argument keys of one indexed static predicate.</summary>
    internal class StaticClauseIndex
    {
        private readonly int[] _addresses;
        private readonly Cell[] _keys;
        private readonly int _start;
        private readonly int _count;
        private readonly StaticBuckets? _buckets;

        internal StaticClauseIndex(int[] addresses, Cell[] keys, int start, int count)
        {
            _addresses = addresses;
            _keys = keys;
            _start = start;
            _count = count;
            if (count >= BucketThreshold)
                _buckets = new StaticBuckets(Keys);
        }

        // Public callers can reuse the key array after registration. Only
        // ordinal buckets read it again when selecting a clause.
        internal StaticClauseIndex(int[] addresses, Cell[] keys)
            : this(addresses, keys, 0, keys.Length)
        {
            if (_buckets?.UsesKeyArray == true)
                _keys = keys.AsSpan().ToArray();
        }

        // Large reload indexes have private, full-length arrays. Their
        // matching ordinals depend on the ordered keys alone.
        internal StaticClauseIndex(int[] addresses, StaticClauseIndex previous)
        {
            System.Diagnostics.Debug.Assert(previous._start == 0 && previous._count == addresses.Length);
            _addresses = addresses;
            _keys = previous._keys;
            _count = addresses.Length;
            _buckets = previous._buckets;
        }

        internal ReadOnlySpan<int> Addresses => _addresses.AsSpan(_start, _count);
        internal ReadOnlySpan<Cell> Keys => _keys.AsSpan(_start, _count);

        // Once the last clause is selected there is no remaining range to search.
        internal int NextAlternative(int current, Cell key) => current + 1 < _count ? NextMatch(current + 1, key) : -1;

        internal int NextMatch(int from, Cell key)
        {
            if (key.IsReference)
                return from < _count ? from : -1;
            return _buckets is null ? ClauseIndexing.NextMatch(Keys, from, key) : _buckets.NextMatch(from, key, _keys);
        }
    }

    // The initial source load emits consecutive bodies after one EnterStatic.
    // Reload and host tables may repeat addresses or refer to unrelated blocks.
    internal sealed class SourceClauseIndex(int entry, int end, int[] addresses, Cell[] keys)
        : StaticClauseIndex(addresses, keys, 0, keys.Length)
    {
        internal int Entry { get; } = entry;

        internal int Candidate(int ordinal, int length)
        {
            var starts = Addresses;
            if ((uint)ordinal >= (uint)starts.Length)
                return -1;
            var start = starts[ordinal];
            var limit = ordinal + 1 < starts.Length ? starts[ordinal + 1] : end;
            return limit - start == length ? start : -1;
        }
    }

    private sealed class StaticBuckets
    {
        private struct MatchRange
        {
            // A singleton stores its clause ordinal directly. Otherwise this
            // is the start of a sorted range in the shared ordinal array.
            internal int Start;
            internal int Count;
        }

        private readonly Dictionary<Cell, MatchRange>? _entries;
        private readonly int[] _repeated = [];
        private readonly int[] _wildcards;
        private readonly int[]? _heads;
        private readonly int[]? _links;

        internal bool UsesKeyArray => _heads is not null;

        internal StaticBuckets(ReadOnlySpan<Cell> keys)
        {
            if (CanUseOrdinals(keys, out var wildcardCount, out var collisions))
            {
                _heads = new int[keys.Length];
                _links = collisions ? new int[keys.Length] : null;
                _wildcards = wildcardCount == 0 ? [] : new int[wildcardCount];
                // Store ordinals plus one so zero means empty. Prepending in
                // reverse preserves source order for collisions and repeats.
                for (var i = keys.Length - 1; i >= 0; i--)
                {
                    if (keys[i].IsReference)
                    {
                        _wildcards[--wildcardCount] = i;
                        continue;
                    }
                    ref var head = ref _heads[Bucket(keys[i], keys.Length)];
                    if (_links is not null)
                        _links[i] = head;
                    head = i + 1;
                }
                return;
            }

            _entries = [];
            wildcardCount = 0;
            for (var i = 0; i < keys.Length; i++)
            {
                if (keys[i].IsReference)
                {
                    wildcardCount++;
                    continue;
                }
                ref var range = ref CollectionsMarshal.GetValueRefOrAddDefault(_entries, keys[i], out _);
                range.Start = i;
                range.Count++;
            }
            _entries.TrimExcess();

            // Reserve each repeated key's range from its exclusive end.
            // Filling backwards leaves Start at the first matching ordinal.
            var length = 0;
            foreach (var (key, range) in _entries)
            {
                if (range.Count > 1)
                {
                    length += range.Count;
                    CollectionsMarshal.GetValueRefOrNullRef(_entries, key).Start = length;
                }
            }
            _repeated = length == 0 ? [] : new int[length];
            _wildcards = wildcardCount == 0 ? [] : new int[wildcardCount];
            if (length == 0 && wildcardCount == 0)
                return;
            for (var i = keys.Length - 1; i >= 0; i--)
            {
                if (keys[i].IsReference)
                {
                    _wildcards[--wildcardCount] = i;
                    continue;
                }
                ref var range = ref CollectionsMarshal.GetValueRefOrNullRef(_entries, keys[i]);
                if (range.Count > 1)
                    _repeated[--range.Start] = i;
            }
        }

        private static int Bucket(Cell key, int count) => (int)((uint)key.GetHashCode() % (uint)count);

        // Bound the work on each retry. Long chains use the dictionary with
        // sorted ordinal lists instead of rescanning a long prefix on redo.
        private static bool CanUseOrdinals(ReadOnlySpan<Cell> keys, out int wildcardCount, out bool collisions)
        {
            wildcardCount = 0;
            collisions = false;
            byte[]? rented = null;
            Span<byte> counts =
                keys.Length <= 256
                    ? stackalloc byte[keys.Length]
                    : (rented = ArrayPool<byte>.Shared.Rent(keys.Length)).AsSpan(0, keys.Length);
            try
            {
                counts.Clear();
                foreach (var key in keys)
                {
                    if (key.IsReference)
                    {
                        wildcardCount++;
                        continue;
                    }
                    var length = ++counts[Bucket(key, keys.Length)];
                    if (length > 8)
                        return false;
                    collisions |= length > 1;
                }
                // A wildcard-only table needs no hash heads or key snapshot.
                return wildcardCount != keys.Length;
            }
            finally
            {
                if (rented is not null)
                    ArrayPool<byte>.Shared.Return(rented);
            }
        }

        internal int NextMatch(int from, Cell key, Cell[] keys)
        {
            var matching = -1;
            if (_heads is not null)
            {
                var candidate = _heads[Bucket(key, _heads.Length)] - 1;
                while (candidate >= 0)
                {
                    if (candidate >= from && keys[candidate] == key)
                    {
                        matching = candidate;
                        break;
                    }
                    if (_links is null)
                        break;
                    candidate = _links[candidate] - 1;
                }
            }
            else if (_entries!.TryGetValue(key, out var entry))
            {
                if (entry.Count > 1)
                    matching = AtOrAfter(_repeated.AsSpan(entry.Start, entry.Count), from);
                else if (entry.Start >= from)
                    matching = entry.Start;
            }
            if (_wildcards.Length == 0)
                return matching;
            var fallback = AtOrAfter(_wildcards, from);
            return matching < 0 ? fallback
                : fallback < 0 ? matching
                : Math.Min(matching, fallback);
        }

        private static int AtOrAfter(ReadOnlySpan<int> entries, int from)
        {
            if (entries[0] >= from)
                return entries[0];
            var position = entries.BinarySearch(from);
            if (position < 0)
                position = ~position;
            return position < entries.Length ? entries[position] : -1;
        }
    }

    /// <summary>
    /// Registers the clause table of an indexed static predicate and returns its identifier, the
    /// operand of <see cref="OpCode.EnterStatic"/>.
    /// </summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public int AddStaticIndex(int[] clauseAddresses, Cell[] firstArgumentKeys)
    {
        ArgumentNullException.ThrowIfNull(clauseAddresses);
        ArgumentNullException.ThrowIfNull(firstArgumentKeys);
        if (clauseAddresses.Length != firstArgumentKeys.Length)
        {
            throw new ArgumentException("Clause addresses and keys must be parallel arrays.", nameof(firstArgumentKeys));
        }

        _staticIndexes.Add(new StaticClauseIndex(clauseAddresses, firstArgumentKeys));
        return _staticIndexes.Count - 1;
    }

    internal StaticClauseIndex StaticIndex(int id) => _staticIndexes[id];

    internal int AddSourceIndex(int entry, int[] addresses, Cell[] keys)
    {
        _staticIndexes.Add(new SourceClauseIndex(entry, CodeLength, addresses, keys));
        return _staticIndexes.Count - 1;
    }

    internal SourceClauseIndex? SourceIndexAt(int entry)
    {
        if ((uint)entry >= (uint)(CodeLength - 1) || _code[entry] != (int)OpCode.EnterStatic)
            return null;
        var id = _code[entry + 1];
        return (uint)id < (uint)_staticIndexes.Count && _staticIndexes[id] is SourceClauseIndex table && table.Entry == entry
            ? table
            : null;
    }

    internal int AddReloadIndex(ReadOnlySpan<int> addresses, ReadOnlySpan<Cell> keys)
    {
        var count = keys.Length;
        if (addresses.Length != count)
            throw new ArgumentException("Clause addresses and keys must be parallel spans.", nameof(keys));
        if (count >= BucketThreshold)
        {
            _staticIndexes.Add(CreateLargeReloadIndex(addresses.ToArray(), keys));
            return _staticIndexes.Count - 1;
        }

        // When a page fills, old tables keep it alive and all choice points
        // still use local ordinals.
        if (count > _reloadKeys.Length - _reloadUsed)
        {
            const int pageSize = 256;
            _reloadAddresses = new int[pageSize];
            _reloadKeys = new Cell[pageSize];
            _reloadUsed = 0;
        }
        addresses.CopyTo(_reloadAddresses.AsSpan(_reloadUsed));
        keys.CopyTo(_reloadKeys.AsSpan(_reloadUsed));
        _staticIndexes.Add(new StaticClauseIndex(_reloadAddresses, _reloadKeys, _reloadUsed, count));
        _reloadUsed += count;
        return _staticIndexes.Count - 1;
    }

    private StaticClauseIndex CreateLargeReloadIndex(int[] addresses, ReadOnlySpan<Cell> keys)
    {
        // Bound the search even if every reload changes keys. Publicly
        // registered tables may use caller-owned arrays and never enter it.
        var recent = _recentReloadIndexes ??= new StaticClauseIndex?[8];
        var i = 0;
        while (i < recent.Length && recent[i] is { } previous && !previous.Keys.SequenceEqual(keys))
            i++;

        var table =
            i < recent.Length && recent[i] is { } match
                ? new StaticClauseIndex(addresses, match)
                : new StaticClauseIndex(addresses, keys.ToArray(), 0, keys.Length);
        if (i > 0)
            Array.Copy(recent, 0, recent, 1, Math.Min(i, recent.Length - 1));
        recent[0] = table;
        return table;
    }

    /// <summary>Appends an instruction with no operands and returns its address.</summary>
    public int Emit(OpCode opCode) => EmitWord((int)opCode);

    /// <summary>Appends an instruction with one operand and returns its address.</summary>
    public int Emit(OpCode opCode, int operand)
    {
        var address = EmitWord((int)opCode);
        EmitWord(operand);
        return address;
    }

    /// <summary>Appends an instruction with two operands and returns its address.</summary>
    public int Emit(OpCode opCode, int first, int second)
    {
        var address = EmitWord((int)opCode);
        EmitWord(first);
        EmitWord(second);
        return address;
    }

    /// <summary>Overwrites the instruction word at <paramref name="address"/>; used to patch forward jumps.</summary>
    public void Patch(int address, int value) => _code[address] = value;

    /// <summary>Adds <paramref name="constant"/> to the pool and returns its index.</summary>
    public int AddConstant(Cell constant)
    {
        if (_constantCount == _constants.Length)
        {
            var capacity = MachineLimits.NextCapacity(_constants.Length, (long)_constantCount + 1, Array.MaxLength);
            if (capacity < 0)
            {
                throw new InvalidOperationException("Program constant pool reached the runtime array limit.");
            }

            Array.Resize(ref _constants, capacity);
        }

        _constants[_constantCount] = constant;
        return _constantCount++;
    }

    // The compiler has not published these tails. Its constant cache must be private to this
    // clause: no permanent compiler or host may retain an index into the captured constant range.
    internal DynamicCodeBlock StoreDynamicCode(int start, int constantStart)
    {
        var length = CodeLength - start;
        var constantLength = _constantCount - constantStart;
        var end = CodeLength;
        for (var address = start; address < end; )
        {
            var code = (OpCode)_code[address];
            var operands = BytecodeLayout.OperandCount(code);
            if (address + operands >= end)
                throw new InvalidOperationException("Incomplete private clause instruction.");
            var target = BytecodeLayout.AddressOperand(code);
            if (target != 0 && (_code[address + target] < start || _code[address + target] >= end))
                throw new InvalidOperationException("Private clause branches must stay inside their allocation.");
            if (
                BytecodeLayout.HasConstantOperand(code)
                && (_code[address + 1] < constantStart || _code[address + 1] >= _constantCount)
            )
                throw new InvalidOperationException("A private clause must own its constant operands.");
            address += operands + 1;
        }

        var codeTarget = _freeDynamicCode.Allocate(length);
        if (codeTarget < 0)
            codeTarget = start;
        var constantTarget = constantLength == 0 ? constantStart : _freeDynamicConstants.Allocate(constantLength);
        if (constantTarget < 0)
            constantTarget = constantStart;

        var codeDelta = codeTarget - start;
        var constantDelta = constantTarget - constantStart;
        for (var address = start; address < end; )
        {
            var code = (OpCode)_code[address];
            var target = BytecodeLayout.AddressOperand(code);
            if (target != 0)
                _code[address + target] += codeDelta;
            if (BytecodeLayout.HasConstantOperand(code))
                _code[address + 1] += constantDelta;
            address += BytecodeLayout.OperandCount(code) + 1;
        }
        if (codeTarget != start)
        {
            Array.Copy(_code, start, _code, codeTarget, length);
            Array.Fill(_code, (int)OpCode.Fail, start, length);
            CodeLength = start;
        }
        if (constantTarget != constantStart)
        {
            Array.Copy(_constants, constantStart, _constants, constantTarget, constantLength);
            Array.Clear(_constants, constantStart, constantLength);
            _constantCount = constantStart;
        }
        return new DynamicCodeBlock(codeTarget, length, constantTarget, constantLength);
    }

    internal void DiscardPrivateCompilation(int start, int constantStart)
    {
        Array.Fill(_code, (int)OpCode.Fail, start, CodeLength - start);
        Array.Clear(_constants, constantStart, _constantCount - constantStart);
        CodeLength = start;
        _constantCount = constantStart;
    }

    internal void ReleaseDynamicCode(DynamicCodeBlock block)
    {
        if (!block.IsAllocated)
            return;
        Array.Fill(_code, (int)OpCode.Fail, block.CodeStart, block.CodeLength);
        Array.Clear(_constants, block.ConstantStart, block.ConstantCount);
        CodeLength = _freeDynamicCode.Release(block.CodeStart, block.CodeLength, CodeLength);
        _constantCount = _freeDynamicConstants.Release(block.ConstantStart, block.ConstantCount, _constantCount);
    }

    private int EmitWord(int word)
    {
        if (CodeLength == _code.Length)
        {
            GrowCode((long)CodeLength + 1);
        }

        var address = CodeLength;
        _code[address] = word;
        CodeLength = address + 1;
        return address;
    }

    private void GrowCode(long required)
    {
        var capacity = MachineLimits.NextCapacity(_code.Length, required, Array.MaxLength);
        if (capacity < 0)
        {
            throw new InvalidOperationException("Program bytecode buffer reached the runtime array limit.");
        }

        // A smaller initial library buffer must not bring every later resize forward.
        // Round in unsigned arithmetic because the next power of two can be 2^31.
        var rounded = BitOperations.RoundUpToPowerOf2((uint)capacity);
        Array.Resize(ref _code, (int)Math.Min(rounded, (uint)Array.MaxLength));
    }

    private void EnsureEntryPoints(int required)
    {
        if (required <= _entryPoints.Length)
        {
            return;
        }

        var capacity = MachineLimits.NextCapacity(_entryPoints.Length, required, Array.MaxLength);
        if (capacity < 0)
        {
            throw new InvalidOperationException("Program predicate table reached the runtime array limit.");
        }

        var previous = _entryPoints.Length;
        Array.Resize(ref _entryPoints, capacity);
        Array.Resize(ref _userPredicates, capacity);
        Array.Fill(_entryPoints, Undefined, previous, capacity - previous);
    }
}
