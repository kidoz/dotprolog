using System.Buffers;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler;

/// <summary>
/// Reads Prolog source, compiles it to bytecode, and runs it. This is the entry point both the
/// <c>dotnet prolog</c> tool and embedding hosts use.
/// </summary>
/// <remarks>
/// This is the runtime-consult path: source becomes bytecode executed by <see cref="Machine"/>. It
/// never emits CLR IL, so it stays valid inside a NativeAOT process. The build-time path that turns
/// Prolog into generated C# is a separate component.
/// </remarks>
public sealed class PrologEngine : IRuntimeCompiler, IReclaimableClauseCompiler, IGrammarRuleExpander, IDisposable
{
    private const int ControlGoalCacheLimit = 1024;

    // Both modes emit about 27,000 library words. Leave room for the first
    // NaturalLanguage reload, including its temporary code (about 32,020 words).
    private const int LibraryCodeCapacity = 32_256;
    private const int LibrarySymbolCapacity = 768;
    private const int MaxValidationCodeRequest = 32 * 1024;

    internal const int MaxSourceChainDepth = 64;
    internal const string SourceChainDepthExceeded = "DPL1020";

    private static readonly LibraryCache ModernLibrary = new();
    private static readonly LibraryCache StrictLibrary = new();

    private readonly ModuleTable _modules;
    private readonly List<int> _pendingDirectives = [];
    private readonly List<int> _pendingInitialization = [];
    private int _pendingMainInitialization = -1;
    private List<int>? _generatedInitialization;
    private List<int>? _generatedMainInitialization;
    private Action<int>? _generatedDirectiveObserver;

    // The files a load has dealt with, each held once however its path is spelled.
    private readonly SourceFileSet _loadedSourceFiles = new();
    private readonly SourceFileSet _loadingSourceFiles = new();
    private readonly SourceFileSet _failedSourceFiles = new();
    private readonly SourceFileSet _includedSources = new();

    // Every file as it was read, in the order the loads first read it.
    private readonly HashSet<string> _sourcesRead = new(StringComparer.Ordinal);

    // Errors escaping validation must use the caller's symbol table for catch/3.
    private readonly Machine? _replacementCaller;
    private Machine SourceErrorMachine => _replacementCaller ?? Machine;

    private Dictionary<string, (SourceFile File, string Text)>? _replacementFiles;
    private WeakReference<string>? _lastLargeSource;
    private ReloadCodeCache? _reloadCode;
    private readonly Dictionary<string, (int Address, int ArgumentCount)> _controlGoals = new(StringComparer.Ordinal);
    private bool _preparationHalted;

    internal CompilationSourceMap? SourceMap { get; set; }

    /// <summary>Creates a modern-mode engine with the core builtins registered and an empty program.</summary>
    public PrologEngine()
        : this(PrologLanguageMode.Modern) { }

    /// <summary>
    /// Creates an engine using <paramref name="languageMode"/>, with
    /// <paramref name="flagOverrides"/> layered over the mode's initial flag values.
    /// </summary>
    public PrologEngine(PrologLanguageMode languageMode, PrologFlagOverrides? flagOverrides = null)
    {
        Program = new BytecodeProgram(languageMode, flagOverrides, new int[LibraryCodeCapacity]);
        // Builtins and libraries intern about 625 atoms and 570 functors.
        Program.Symbols.EnsureAtomAndFunctorCapacity(LibrarySymbolCapacity, LibrarySymbolCapacity);
        _modules = new ModuleTable(Program.Modules);
        CoreBuiltins.RegisterAll(Program);
        Machine = new Machine(Program);
        Program.RuntimeCompiler = this;

        // The bundled sources use codes regardless of the host's reader settings.
        Program.Flags.DoubleQuotes = DoubleQuotesMode.Codes;
        var library = languageMode == PrologLanguageMode.StrictIso ? StrictLibrary : ModernLibrary;
        library.Load(Program, Machine, _modules);
        Program.PrepareLibraryExtensions();
        Program.Flags.DoubleQuotes = Program.InitialDoubleQuotes;
    }

    // Only the constructor has a pristine program with the same core registrations.
    // A library loaded into an existing program must resolve that program's imports and definitions.
    private sealed class LibraryCache
    {
        private readonly Lock _gate = new();
        private BytecodeProgram.LibraryImage? _image;

        internal void Load(BytecodeProgram program, Machine machine, ModuleTable modules)
        {
            var image = Volatile.Read(ref _image);
            if (image is null)
            {
                lock (_gate)
                {
                    image = _image;
                    if (image is null)
                    {
                        var bootstrap = new ProgramLoader.BundledLibrary(BootstrapLibrary.Source, "bootstrap");
                        // The standard library has 689 clauses in 300 predicates. These are
                        // initial capacities only, so adding clauses needs no matching edit.
                        var standard = new ProgramLoader.BundledLibrary(
                            StandardLibrary.Source,
                            "library",
                            clauseCapacity: 700,
                            predicateCapacity: 300
                        );
                        bootstrap.Load(program, machine, modules);
                        standard.Load(program, machine, modules);
                        if (bootstrap.HasOnlyStaticClauses && standard.HasOnlyStaticClauses)
                            Volatile.Write(ref _image, new BytecodeProgram.LibraryImage(program));
                        return;
                    }
                }
            }
            image.Install(program);
        }
    }

    // Compile a replacement without executing its directives or publishing
    // anything to live callers. Resolution needs signatures, not clause bodies,
    // executable addresses or copies of a suspended machine's choice points.
    private PrologEngine(PrologEngine live, int[] validationCode, int sourceLength)
    {
        _replacementCaller = live.Machine;
        _replacementFiles = new(StringComparer.Ordinal);
        _sourcesRead = live._sourcesRead;
        _loadedSourceFiles.CopyFrom(live._loadedSourceFiles);
        _loadingSourceFiles.CopyFrom(live._loadingSourceFiles);
        _failedSourceFiles.CopyFrom(live._failedSourceFiles);
        LibraryFiles = live.LibraryFiles;

        var program = live.Program;
        Program = new BytecodeProgram(program.LanguageMode, new() { DoubleQuotes = program.InitialDoubleQuotes }, validationCode);
        Program.Operators.ReplaceWith(program.Operators);
        Program.CharacterConversions.ReplaceWith(program.CharacterConversions);
        Program.Flags.ReplaceWith(program.Flags);
        _modules = live._modules.CopyForPreparation(Program.Modules);

        var count = program.Builtins.DistinctFunctorCount;
        int[]? rented = null;
        Span<int> builtins = count <= 512 ? stackalloc int[count] : (rented = ArrayPool<int>.Shared.Rent(count)).AsSpan(0, count);
        try
        {
            program.Builtins.CopySortedFunctors(builtins);
            CopyValidationSignatures(program, builtins, sourceLength);
        }
        finally
        {
            if (rented is not null)
                ArrayPool<int>.Shared.Return(rented);
        }

        Machine = new Machine(Program, forSourceValidation: true);
        Program.RuntimeCompiler = this;
    }

    private void CopyValidationSignatures(BytecodeProgram program, ReadOnlySpan<int> builtins, int sourceLength)
    {
        // The bundled predicates occupy 5 ranges in Modern and 61 in Strict ISO.
        using var definitions = new BytecodeProgram.DefinitionRanges(
            program,
            stackalloc int[BytecodeProgram.DefinitionRanges.StackCapacity]
        );
        // A builtin can also have a definition. Gaps and host-only symbols need
        // no space here, and several arities can share one name.
        var estimate = (long)builtins.Length + definitions.DefinitionCount + Program.Symbols.FunctorCount;
        var signatures = (int)Math.Min(estimate, program.Symbols.FunctorCount);

        // Strict ISO starts with about 405 signatures. Once the first 512 slots
        // fill up, leave the same room for new names as in Modern.
        var minimum = program.LanguageMode == PrologLanguageMode.StrictIso && signatures <= 512 ? 416 : LibrarySymbolCapacity;
        var atoms = Math.Min(signatures, program.Symbols.AtomCount);

        // A small replacement can reuse names shared by several arities. Leave
        // room for one new atom per source character. Includes can still grow the table.
        if (atoms > LibrarySymbolCapacity && sourceLength < atoms)
        {
            var names = program.EstimatePredicateNameCount(builtins, definitions);
            atoms = (int)Math.Min(atoms, (long)names + Program.Symbols.AtomCount + sourceLength);
        }

        Program.Symbols.EnsureAtomAndFunctorCapacity(Math.Max(minimum, atoms), Math.Max(minimum, signatures));
        Program.Builtins.EnsureCapacity(builtins.Length);

        // Merge in live functor order. A shared ID needs both registrations.
        var nextBuiltin = 0;
        foreach (var (start, end) in definitions)
        {
            for (var id = start; id < end; id++)
            {
                while (nextBuiltin < builtins.Length && builtins[nextBuiltin] <= id)
                    RegisterBuiltin(builtins[nextBuiltin++]);

                var functor = program.Symbols.GetFunctor(id);
                var target = Program.Symbols.InternFunctor(program.Symbols.AtomName(functor.NameAtom), functor.Arity);
                if (program.IsDynamic(id))
                    Program.DeclareDynamic(target, program.IsUserPredicate(id));
                else
                    Program.DefinePredicate(target, BytecodeProgram.TopLevelReturnAddress, program.IsUserPredicate(id));
            }
        }
        while (nextBuiltin < builtins.Length)
            RegisterBuiltin(builtins[nextBuiltin++]);

        void RegisterBuiltin(int id)
        {
            var functor = program.Symbols.GetFunctor(id);
            Program.Builtins.Register(
                program.Symbols.AtomName(functor.NameAtom),
                functor.Arity,
                static _ => throw new InvalidOperationException("Cannot execute a builtin during replacement validation.")
            );
        }
    }

    private ParseResult ReadTerm(string text)
    {
        var user = Program.UserReaderState;
        var parsed = TermReader.ReadTerm(
            text,
            operators: user.Operators,
            characterConversions: user.CharacterConversions,
            flags: user.Flags
        );
        // ClauseCompiler normally normalizes double quotes using the source unit's flags.
        // Resolve a different user convention before handing the host goal to it.
        if (parsed.Success && parsed.Clauses.Count == 1 && user.Flags.DoubleQuotes != Program.Flags.DoubleQuotes)
        {
            return parsed with
            {
                Clauses = [TermNormalizer.Normalize(parsed.Clauses[0], user.Flags.DoubleQuotes, user.Flags.CodePointCharacters)],
            };
        }

        return parsed;
    }

    /// <summary>Closes program-owned streams, leaving host-owned standard streams open.</summary>
    /// <remarks>Call after the engine has stopped executing; the engine is not thread-safe.</remarks>
    public void Dispose() => Machine.Dispose();

    /// <summary>The program this engine loads into.</summary>
    public BytecodeProgram Program { get; }

    /// <summary>Explicit library aliases resolved by use_module(library(Name)); no network access occurs.</summary>
    public IReadOnlyDictionary<string, string> LibraryFiles { get; set; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The machine that executes the program.</summary>
    public Machine Machine { get; }

    /// <summary>
    /// Upper bounds on the machine's heap, environment stack, trail, and choice points. Crossing a
    /// bound raises ISO <c>resource_error(memory)</c>. Set only while the engine is idle.
    /// </summary>
    public MachineLimits Limits
    {
        get => Machine.Limits;
        set => Machine.Limits = value;
    }

    /// <summary>Where the program's output goes.</summary>
    public TextWriter Output
    {
        get => Machine.Output;
        set => Machine.Output = value;
    }

    /// <summary>Where warnings and diagnostics raised while running the program go.</summary>
    public TextWriter Error
    {
        get => Machine.Error;
        set => Machine.Error = value;
    }

    /// <summary>Where the program's <c>read/1</c> and friends take their input from.</summary>
    public TextReader Input
    {
        get => Machine.Input;
        set => Machine.Input = value;
    }

    /// <summary>Reads and compiles the Prolog file at <paramref name="path"/>.</summary>
    /// <remarks>
    /// The file is loaded at most once while a load is in progress: a file that reaches itself
    /// again through <c>use_module/1,2</c> or <c>ensure_loaded/1</c> is satisfied by that load.
    /// </remarks>
    /// <exception cref="PrologException">
    /// The file cannot be read or the path does not name a source file, reported as
    /// <c>permission_error(open, source_sink, Path)</c>, <c>existence_error(source_sink, Path)</c>
    /// or <c>domain_error(source_sink, Path)</c>; or a directive raised an error.
    /// </exception>
    public LoadResult ConsultFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string absolute;
        try
        {
            absolute = Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException)
        {
            // The runtime path cannot reach this: it resolves the file first. A host can.
            var caller = SourceErrorMachine;
            throw PrologErrors.Domain(caller, "source_sink", Cell.Atom(caller.Symbols.InternAtom(path)));
        }

        return ConsultDependency(ResolveFile(absolute), 0);
    }

    internal LoadResult ConsultDependency(SourceFile source, int sourceDepth, (SourceSpan Span, string? File)? ensureSite = null)
    {
        // A file further up the load chain that loads itself again, directly or through another
        // file, is satisfied by the load in progress. Loading it a second time would define its
        // clauses twice and run its directives and initialization goals twice.
        if (!_loadingSourceFiles.Add(source))
        {
            return new LoadResult([], [], []);
        }

        try
        {
            _failedSourceFiles.Remove(source);
            string text;
            try
            {
                text = ReadSource(source);
            }
            catch (PrologException error) when (ensureSite is { } site)
            {
                // Only opening the requested file is an ensure_loaded/1
                // diagnostic. A directive inside it can throw its own ball.
                var diagnostic = new Diagnostic(
                    CompilerDiagnosticIds.EnsureLoadedNotFound,
                    DiagnosticSeverity.Error,
                    error.Message,
                    site.Span,
                    site.File
                );
                return new LoadResult([diagnostic], [], []);
            }
            var loaded = ConsultText(text, source, sourceDepth);
            if (loaded.Success && !loaded.Halted)
            {
                _loadedSourceFiles.Add(source);
            }

            return loaded;
        }
        finally
        {
            _loadingSourceFiles.Remove(source);
            // A provisional module name breaks import cycles. After an
            // interrupted first load it must not prevent a corrected retry.
            if (!_loadedSourceFiles.Contains(source))
                _failedSourceFiles.Add(source);
        }
    }

    /// <summary>
    /// Every file a load has read besides the text it was given: the targets of <c>include/1</c>,
    /// <c>ensure_loaded/1</c> and <c>use_module/1,2</c>, in the order they were first read. A build
    /// treats them as inputs, since they are not in the project's source glob.
    /// </summary>
    public IReadOnlyCollection<string> SourcesRead => _sourcesRead;

    /// <summary>Whether <paramref name="file"/> is being loaded, so a cycle back to it needs no second load.</summary>
    internal bool IsLoadingSource(SourceFile file) => _loadingSourceFiles.Contains(file);

    /// <summary>Whether a load has expanded <paramref name="path"/> through <c>include/1</c>.</summary>
    internal bool WasIncluded(string path) => _includedSources.Contains(new SourceFile(path));

    /// <summary>
    /// Every file a load has expanded through <c>include/1</c>, each spelled as the file system
    /// spells it. A file never includes itself, so each was included by another unit.
    /// </summary>
    internal IReadOnlyCollection<string> IncludedSources => _includedSources.Files;

    /// <summary>
    /// Reads a source file. A file the process cannot read becomes the error <c>consult/1</c>
    /// reports, so a program can catch it and a host sees a <see cref="PrologException"/>, rather
    /// than an exception that belongs to the operating system.
    /// </summary>
    private string ReadSource(SourceFile file)
    {
        try
        {
            var text = ReadSourceText(file);
            _sourcesRead.Add(file.Name);
            return text;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            var caller = SourceErrorMachine;
            var culprit = Cell.Atom(caller.Symbols.InternAtom(file.Name));

            throw exception switch
            {
                FileNotFoundException or DirectoryNotFoundException => PrologErrors.Existence(caller, "source_sink", culprit),
                UnauthorizedAccessException => PrologErrors.Permission(caller, "open", "source_sink", culprit),
                _ => PrologErrors.System(caller),
            };
        }
    }

    // A replacement publishes the dependency text it validated. If a directive changes
    // a link in between, that text still belongs to the file it was read from.
    internal SourceFile ResolveFile(string absolute) =>
        _replacementFiles is not null && _replacementFiles.TryGetValue(absolute, out var saved)
            ? saved.File
            : new SourceFile(absolute);

    private string ReadSourceText(SourceFile file)
    {
        if (_replacementFiles is not null && _replacementFiles.TryGetValue(file.Name, out var saved))
            return saved.Text;

        var text = ReadSourceFile(file.Name);
        _replacementFiles?.Add(file.Name, (file, text));
        return text;
    }

    private string ReadSourceFile(string path)
    {
        const int maxPooledBytes = 1024 * 1024;
        using var reader = File.OpenText(path);
        var stream = reader.BaseStream;
        var length = stream.CanSeek ? stream.Length : 0;
        if (length is <= 0 or > maxPooledBytes)
            return reader.ReadToEnd();

        // The byte length is only a sizing hint. StreamReader detects the BOM,
        // and a file that grows during the read must still be read to EOF.
        var buffer = ArrayPool<char>.Shared.Rent((int)length);
        try
        {
            var count = reader.ReadBlock(buffer, 0, buffer.Length);
            var content = buffer.AsSpan(0, count);
            if (count == buffer.Length && reader.Peek() >= 0)
                return string.Concat(content, reader.ReadToEnd().AsSpan());
            return SourceString(content);
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer, clearArray: true);
        }
    }

    // Keep at most one weak reference per engine. Small includes leave it
    // alone. Reuse depends on every decoded character, never file metadata.
    private string SourceString(ReadOnlySpan<char> content)
    {
        if (content.Length < 32 * 1024)
            return new string(content);
        if (_lastLargeSource?.TryGetTarget(out var previous) == true && content.SequenceEqual(previous))
            return previous;

        var text = new string(content);
        if (_lastLargeSource is null)
            _lastLargeSource = new WeakReference<string>(text);
        else
            _lastLargeSource.SetTarget(text);
        return text;
    }

    internal bool HasFailedSource(SourceFile file) => _failedSourceFiles.Contains(file);

    internal bool NeedsEnsureLoaded(SourceFile file) => !_loadedSourceFiles.Contains(file) && !_loadingSourceFiles.Contains(file);

    /// <summary>Reads and compiles <paramref name="text"/> as a Prolog source unit.</summary>
    /// <param name="text">Prolog source.</param>
    /// <param name="fileName">File name used in diagnostics, when known.</param>
    public LoadResult ConsultText(string text, string? fileName = null) => ConsultText(text, SourceFile.FromName(fileName), 0);

    internal LoadResult ConsultImplementationText(string text, string? fileName = null) =>
        ConsultText(text, SourceFile.FromName(fileName), 0, implementation: true, allowReservedSourceNames: true);

    internal LoadResult ConsultHarnessText(string text, string? fileName = null) =>
        ConsultText(text, SourceFile.FromName(fileName), 0, allowReservedSourceNames: true);

    private LoadResult ConsultText(
        string text,
        SourceFile? file,
        int sourceDepth,
        bool implementation = false,
        bool allowReservedSourceNames = false
    )
    {
        ArgumentNullException.ThrowIfNull(text);

        var sites = new SourceLoadContext();
        if (_replacementCaller is null && file is not null && _modules.SourceDefinitions.ContainsKey(file.Canonical))
        {
            var previous = _replacementFiles;
            try
            {
                ParseResult parsed;
                // Estimate one word per three source characters. Includes and dense
                // clauses can grow into a private array.
                var code = ArrayPool<int>.Shared.Rent(Math.Clamp(text.Length / 3, 512, MaxValidationCodeRequest));
                try
                {
                    using var check = new PrologEngine(this, code, text.Length);
                    parsed = check.ReadProgramWithIncludes(text, file, sourceDepth, sites);
                    sites.RequiresLiveRead |= SourceMap is not null || _generatedDirectiveObserver is not null;
                    if (!sites.RequiresLiveRead)
                        sites.BeginValidation();
                    var validation = check.PrepareText(parsed, sites, file, implementation, allowReservedSourceNames);
                    if (!validation.Success)
                        return new LoadResult(validation.Diagnostics, [], []);
                    _replacementFiles = check._replacementFiles;
                }
                finally
                {
                    ArrayPool<int>.Shared.Return(code, clearArray: true);
                }

                // The validator started with a copy of this reader. Ordinary syntax
                // and source sites can cross the boundary, but module declarations,
                // include tracking and source maps need their live reader callbacks.
                if (sites.RequiresLiveRead)
                {
                    sites = new SourceLoadContext();
                    parsed = ReadProgramWithIncludes(text, file, sourceDepth, sites);
                }
                else
                {
                    sites.UseValidatedClauses();
                    // Finish the same reader scope as a full read, including the
                    // reset of operator and character-conversion enumeration tokens.
                    new IsoModuleReaderState(Program, _modules.UserTextPrepared).Complete();
                }

                return PrepareText(parsed, sites, file, implementation, allowReservedSourceNames, replacement: true);
            }
            finally
            {
                _replacementFiles = previous;
            }
        }
        var source = ReadProgramWithIncludes(text, file, sourceDepth, sites);
        return PrepareText(source, sites, file, implementation, allowReservedSourceNames);
    }

    private LoadResult PrepareText(
        ParseResult parsed,
        SourceLoadContext sourceSites,
        SourceFile? file,
        bool implementation,
        bool allowReservedSourceNames,
        bool replacement = false
    )
    {
        if (!parsed.Success)
        {
            return new LoadResult(parsed.Diagnostics, [], []);
        }

        var loader = new ProgramLoader(
            Program,
            Machine,
            _modules,
            userPredicates: !implementation,
            libraryFiles: LibraryFiles,
            allowReservedSourceNames: allowReservedSourceNames
        )
        {
            SourceMap = SourceMap,
            SourceContext = sourceSites,
            ReloadCode =
                replacement && Program.ReuseDynamicCode && SourceMap is null && _generatedDirectiveObserver is null
                    ? _reloadCode ??= new ReloadCodeCache()
                    : null,
        };
        Func<int, RunResult>? directiveExecutor =
            _replacementCaller is not null || Machine.IsRunning ? null
            : _generatedDirectiveObserver is not null ? ObserveGeneratedDirective
            : ExecutePreparationDirective;
        var loaded = loader.LoadSource(parsed.Clauses, file, directiveExecutor);
        List<Diagnostic> diagnostics = [.. parsed.Diagnostics, .. loaded.Diagnostics];
        if (loaded.Halted)
            return loaded with { Diagnostics = diagnostics };

        // Which module a file declared is what use_module/1 needs to know when it is imported later.
        if (loaded.Success && file is not null && File.Exists(file.Name))
        {
            _modules.RecordCanonicalLoad(file.Canonical, loader.Module);
            _loadedSourceFiles.Add(file);
        }

        if (loaded.Success)
        {
            if (_generatedInitialization is null)
            {
                _pendingDirectives.AddRange(loaded.DirectiveAddresses);
                EnqueueInitialization(loaded.InitializationAddresses, loader.MainInitializationAddress);
            }
            else
            {
                CollectGeneratedInitialization(
                    loaded.InitializationAddresses,
                    loader.MainInitializationAddress,
                    _generatedInitialization,
                    _generatedMainInitialization!
                );
            }
        }

        return new LoadResult(diagnostics, loaded.DirectiveAddresses, loaded.InitializationAddresses);
    }

    /// <summary>
    /// Compiles a build-time source while reporting each executable directive at its publication
    /// point. Generated backends use the snapshots to reproduce source preparation at application
    /// startup.
    /// </summary>
    internal LoadResult CompileForGeneratedCode(
        string text,
        string? fileName,
        Action<int> directiveObserver,
        List<int> initialization,
        List<int> mainInitialization,
        bool allowReservedSourceNames = false
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(directiveObserver);
        ArgumentNullException.ThrowIfNull(initialization);
        ArgumentNullException.ThrowIfNull(mainInitialization);

        // Every compiled source is also a unit of its own. One that an earlier source has already
        // loaded, through ensure_loaded/1 or use_module/1,2, or taken into its own text through
        // include/1, is already in the program: compiling it again would define its clauses twice
        // and run its directives and initialization goals twice.
        var file = SourceFile.FromName(fileName);
        if (file is not null && (_loadedSourceFiles.Contains(file) || _includedSources.Contains(file)))
        {
            return new LoadResult([], [], []);
        }

        var sourceSites = new SourceLoadContext();
        var parsed = ReadProgramWithIncludes(text, file, 0, sourceSites);
        if (!parsed.Success)
        {
            return new LoadResult(parsed.Diagnostics, [], []);
        }

        var previousObserver = _generatedDirectiveObserver;
        var previousInitialization = _generatedInitialization;
        var previousMain = _generatedMainInitialization;
        _generatedDirectiveObserver = directiveObserver;
        _generatedInitialization = initialization;
        _generatedMainInitialization = mainInitialization;

        try
        {
            if (file is not null)
            {
                _loadingSourceFiles.Add(file);
            }

            var loader = new ProgramLoader(
                Program,
                Machine,
                _modules,
                userPredicates: true,
                libraryFiles: LibraryFiles,
                allowReservedSourceNames: allowReservedSourceNames
            )
            {
                SourceMap = SourceMap,
                SourceContext = sourceSites,
            };
            var loaded = loader.LoadSource(parsed.Clauses, file, ObserveGeneratedDirective);
            List<Diagnostic> diagnostics = [.. parsed.Diagnostics, .. loaded.Diagnostics];
            if (loaded.Success)
            {
                if (file is not null)
                {
                    _modules.RecordCanonicalLoad(file.Canonical, loader.Module);
                    _loadedSourceFiles.Add(file);
                }

                CollectGeneratedInitialization(
                    loaded.InitializationAddresses,
                    loader.MainInitializationAddress,
                    initialization,
                    mainInitialization
                );
            }

            return new LoadResult(diagnostics, loaded.DirectiveAddresses, loaded.InitializationAddresses);
        }
        finally
        {
            if (file is not null)
            {
                _loadingSourceFiles.Remove(file);
            }

            _generatedDirectiveObserver = previousObserver;
            _generatedInitialization = previousInitialization;
            _generatedMainInitialization = previousMain;
        }
    }

    private RunResult ObserveGeneratedDirective(int address)
    {
        _generatedDirectiveObserver!(address);
        return RunResult.Success;
    }

    private void EnqueueInitialization(IReadOnlyList<int> addresses, int main)
    {
        foreach (var address in addresses)
        {
            if (address != main)
            {
                _pendingInitialization.Add(address);
            }
        }

        if (main >= 0)
        {
            _pendingMainInitialization = main;
        }
    }

    private static void CollectGeneratedInitialization(
        IReadOnlyList<int> addresses,
        int main,
        List<int> initialization,
        List<int> mainInitialization
    )
    {
        foreach (var address in addresses)
        {
            if (address != main)
            {
                initialization.Add(address);
            }
        }

        if (main >= 0)
        {
            mainInitialization.Clear();
            mainInitialization.Add(main);
        }
    }

    /// <summary>
    /// Reads a source unit while expanding ISO <c>include/1</c> declarations at their source
    /// position. All nested readers share the program's reader state.
    /// </summary>
    private ParseResult ReadProgramWithIncludes(string text, SourceFile? root, int sourceDepth, SourceLoadContext sourceSites)
    {
        // A file met again on the way down is a cycle, however its path is spelled this time.
        SourceFileSet active = new();
        List<Diagnostic> moduleTextErrors = [];
        var moduleReaderState = new IsoModuleReaderState(Program, _modules.UserTextPrepared);
        if (root is not null && File.Exists(root.Name))
        {
            active.Add(root);
        }

        try
        {
            var result = ReadSource(text, root?.Name, sourceDepth);
            sourceSites.RequiresLiveRead |= moduleReaderState.HasModuleText;

            return moduleTextErrors.Count == 0
                ? result
                : result with
                {
                    Diagnostics = [.. result.Diagnostics, .. moduleTextErrors],
                };
        }
        finally
        {
            moduleReaderState.Complete();
        }

        ParseResult ReadSource(string source, string? sourceName, int depth)
        {
            SourceMap?.Register(sourceName, source);
            return TermReader.ReadProgramCore(
                source,
                sourceName,
                Program.Operators,
                Program.CharacterConversions,
                Program.Flags,
                clause => ExpandInclude(clause, sourceName, depth),
                (clause, hasStringTerm) =>
                {
                    if (hasStringTerm)
                        sourceSites.RegisterQuoted(clause);
                    // The loader already knows the top-level file and its depth.
                    if (depth != 0)
                        sourceSites.Register(clause, depth, sourceName);
                    SourceMap?.SetDocument(clause, sourceName);

                    if (moduleReaderState.AtBoundary(clause) is { } invalid)
                    {
                        moduleTextErrors.Add(invalid);
                    }
                },
                moduleReaderState.AfterReaderDirective
            );
        }

        ParseResult? ExpandInclude(SyntaxTerm clause, string? includingFile, int includingDepth)
        {
            if (
                clause is not CompoundTerm { Name: ":-", Arity: 1 } directive
                || directive.Arguments[0] is not CompoundTerm { Name: "include", Arity: 1 } include
            )
            {
                return null;
            }

            if (include.Arguments[0] is not AtomTerm file)
            {
                return IncludeError(
                    CompilerDiagnosticIds.InvalidIncludeDeclaration,
                    "include/1 needs an atom naming a source file.",
                    include.Arguments[0].Span,
                    includingFile
                );
            }

            var path = ResolveSourcePath(file.Name, includingFile);
            if (path is null)
            {
                return IncludeError(
                    CompilerDiagnosticIds.IncludeNotFound,
                    $"No file for include({file.Name}).",
                    file.Span,
                    includingFile
                );
            }

            var included = ResolveFile(path);
            if (!active.Add(included))
            {
                return IncludeError(
                    CompilerDiagnosticIds.IncludeCycle,
                    $"Recursive include of '{path}'.",
                    file.Span,
                    includingFile
                );
            }

            try
            {
                if (includingDepth >= MaxSourceChainDepth)
                {
                    return IncludeError(
                        SourceChainDepthExceeded,
                        $"Source dependency chain exceeds the maximum depth of {MaxSourceChainDepth}.",
                        file.Span,
                        includingFile
                    );
                }

                _sourcesRead.Add(path);
                _includedSources.Add(included);
                sourceSites.RequiresLiveRead = true;
                return ReadSource(ReadSourceText(included), path, includingDepth + 1);
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return IncludeError(
                    CompilerDiagnosticIds.IncludeNotFound,
                    $"Could not read included file '{path}': {exception.Message}",
                    file.Span,
                    includingFile
                );
            }
            finally
            {
                active.Remove(included);
            }
        }
    }

    /// <summary>Switches the shared lexer state at ISO interface and body boundaries.</summary>
    private sealed class IsoModuleReaderState
    {
        private readonly BytecodeProgram _program;
        private readonly OperatorTable _rootOperators;
        private readonly CharacterConversionTable _rootConversions;
        private readonly PrologFlags _rootFlags;
        private readonly Stack<string> _enclosingModules = [];
        private readonly HashSet<string> _startedBodies = new(StringComparer.Ordinal);
        private string? _activeModule;
        private bool _implicitUserActive;
        internal bool HasModuleText { get; private set; }
        private bool _pendingImplicitUser;
        private readonly HashSet<string> _interfaces = new(StringComparer.Ordinal);
        private ModuleDefinition? _interface;

        internal IsoModuleReaderState(BytecodeProgram program, bool userTextPrepared)
        {
            _program = program;
            _rootOperators = program.Operators.Copy();
            _rootConversions = program.CharacterConversions.Copy();
            _rootFlags = program.Flags.Copy();
            if (userTextPrepared)
            {
                _interfaces.Add(ModuleTable.UserModule);
            }
            if (program.Modules.User.InterfacePrepared)
            {
                _startedBodies.Add(ModuleTable.UserModule);
            }
        }

        /// <summary>Observes one term; returns a diagnostic when a module name is not usable.</summary>
        internal Diagnostic? AtBoundary(SyntaxTerm clause)
        {
            if (clause is not CompoundTerm { Name: ":-", Arity: 1, Arguments: [CompoundTerm marker] })
            {
                ObserveImplicitUserTerm();
                return null;
            }

            if (
                marker is
                {
                    Name: "module" or "end_module" or "body" or "end_body",
                    Arity: 1,
                    Arguments: [AtomTerm { Name.Length: 0 } name]
                }
            )
            {
                return new Diagnostic(
                    CompilerDiagnosticIds.InvalidModuleDeclaration,
                    DiagnosticSeverity.Error,
                    "A module name must be a non-empty atom.",
                    name.Span,
                    null
                );
            }

            if (ProgramLoader.IsIsoModuleDirective(marker))
            {
                if (!HasModuleText)
                {
                    HasModuleText = true;
                    MaterializePendingImplicitUserBody();
                }
            }

            if (marker is { Name: "module" or "body", Arity: 1, Arguments: [AtomTerm startName] })
            {
                if (_implicitUserActive)
                {
                    CloseImplicitUserBody();
                }

                if (_activeModule is not null)
                {
                    if (marker.Name != "body" || _activeModule != ModuleTable.UserModule)
                    {
                        return null;
                    }

                    if (_program.Modules.TryGet(_activeModule, out var enclosing))
                    {
                        enclosing!.SeedReaderState(_program.Operators, _program.CharacterConversions, _program.Flags);
                    }

                    _enclosingModules.Push(_activeModule);
                }
                else
                {
                    CaptureRoot();
                }

                var startDefinition = _program.Modules.Declare(startName.Name);
                if (marker.Name == "module")
                {
                    // The loader diagnoses duplicate or late interfaces. Parse their
                    // directives in isolation so they cannot reset a valid reader.
                    if (
                        startDefinition.InterfacePrepared
                        || !_interfaces.Add(startName.Name)
                        || (startName.Name == ModuleTable.UserModule && _startedBodies.Contains(startName.Name))
                    )
                    {
                        startDefinition = new ModuleDefinition(_program.Modules, startName.Name);
                    }
                    _interface = startDefinition;
                    startDefinition.SeedReaderState(_rootOperators, _rootConversions, _rootFlags);
                }
                else
                {
                    if (startName.Name == ModuleTable.UserModule && _startedBodies.Add(startName.Name))
                    {
                        startDefinition.SeedReaderState(_rootOperators, _rootConversions, _rootFlags);
                    }

                    startDefinition.RecordPreparedBody();
                }

                Install(startDefinition);
                _activeModule = startName.Name;
                return null;
            }

            if (
                marker is { Name: "end_module" or "end_body", Arity: 1, Arguments: [AtomTerm endName] }
                && _activeModule == endName.Name
                && _program.Modules.TryGet(endName.Name, out var endDefinition)
            )
            {
                if (_interface is null)
                {
                    endDefinition!.SeedReaderState(_program.Operators, _program.CharacterConversions, _program.Flags);
                }

                // The first user body must inherit its explicit interface,
                // just like a named module, even when the body is implicit.
                if (_interface == endDefinition && endName.Name == ModuleTable.UserModule)
                {
                    _startedBodies.Add(ModuleTable.UserModule);
                }

                _interface = null;
                if (_enclosingModules.TryPop(out var enclosingModule))
                {
                    var enclosing = _program.Modules.Declare(enclosingModule);
                    enclosing.RecordPreparedBody();
                    Install(enclosing);
                    _activeModule = enclosingModule;
                }
                else
                {
                    if (endName.Name == ModuleTable.UserModule)
                    {
                        CaptureRoot();
                    }

                    Restore();
                    _activeModule = null;
                }

                return null;
            }

            ObserveImplicitUserTerm();

            if (_interface is not null)
            {
                // The clause was parsed using the enclosing text state. Apply its declarations
                // to the future body state, then restore the interface reader before advancing.
                Install(_interface);
            }

            ApplyFlagDirective(marker);
            return null;
        }

        internal void AfterReaderDirective(SyntaxTerm clause)
        {
            if (_interface is not null)
            {
                _interface.SeedReaderState(_program.Operators, _program.CharacterConversions, _program.Flags);
                Restore();
            }
        }

        internal void Restore()
        {
            _program.Operators.ReplaceWith(_rootOperators);
            _program.CharacterConversions.ReplaceWith(_rootConversions);
            _program.Flags.ReplaceWith(_rootFlags);
        }

        internal void Complete()
        {
            if (_implicitUserActive)
            {
                CloseImplicitUserBody();
            }

            Restore();
        }

        private void Install(ModuleDefinition definition)
        {
            _program.Operators.ReplaceWith(definition.Operators);
            _program.CharacterConversions.ReplaceWith(definition.CharacterConversions);
            _program.Flags.ReplaceWith(definition.Flags);
        }

        private void CaptureRoot()
        {
            _rootOperators.ReplaceWith(_program.Operators);
            _rootConversions.ReplaceWith(_program.CharacterConversions);
            _rootFlags.ReplaceWith(_program.Flags);
        }

        private void StartImplicitUserBody()
        {
            CaptureRoot();
            var user = _program.Modules.Declare(ModuleTable.UserModule);
            if (_startedBodies.Add(ModuleTable.UserModule))
            {
                user.SeedReaderState(_rootOperators, _rootConversions, _rootFlags);
            }

            user.RecordPreparedBody();
            Install(user);
            _activeModule = ModuleTable.UserModule;
            _implicitUserActive = true;
        }

        private void ObserveImplicitUserTerm()
        {
            if (_activeModule is not null)
            {
                return;
            }

            if (HasModuleText)
            {
                StartImplicitUserBody();
            }
            else
            {
                _pendingImplicitUser = true;
            }
        }

        private void MaterializePendingImplicitUserBody()
        {
            if (!_pendingImplicitUser)
            {
                return;
            }

            var user = _program.Modules.Declare(ModuleTable.UserModule);
            user.SeedReaderState(_rootOperators, _rootConversions, _rootFlags);
            user.RecordPreparedBody();
            user.SeedReaderState(_program.Operators, _program.CharacterConversions, _program.Flags);
            _startedBodies.Add(ModuleTable.UserModule);
            CaptureRoot();
            _pendingImplicitUser = false;
        }

        private void CloseImplicitUserBody()
        {
            var user = _program.Modules.Declare(ModuleTable.UserModule);
            user.SeedReaderState(_program.Operators, _program.CharacterConversions, _program.Flags);
            CaptureRoot();
            _activeModule = null;
            _implicitUserActive = false;
        }

        private void ApplyFlagDirective(CompoundTerm goal)
        {
            if (goal is not { Name: "set_prolog_flag", Arity: 2, Arguments: [AtomTerm flag, AtomTerm value] })
            {
                return;
            }

            switch (flag.Name, value.Name)
            {
                case ("char_conversion", "on"):
                    _program.Flags.SetCharConversion(true);
                    break;
                case ("char_conversion", "off"):
                    _program.Flags.SetCharConversion(false);
                    break;
                case ("debug", "on"):
                    _program.Flags.Debug = true;
                    break;
                case ("debug", "off"):
                    _program.Flags.Debug = false;
                    break;
                case ("double_quotes", "codes"):
                    _program.Flags.DoubleQuotes = DoubleQuotesMode.Codes;
                    break;
                case ("double_quotes", "chars"):
                    _program.Flags.DoubleQuotes = DoubleQuotesMode.Chars;
                    break;
                case ("double_quotes", "atom"):
                    _program.Flags.DoubleQuotes = DoubleQuotesMode.Atom;
                    break;
                case ("double_quotes", "string") when _program.InitialDoubleQuotes == DoubleQuotesMode.String:
                    _program.Flags.DoubleQuotes = DoubleQuotesMode.String;
                    break;
                case ("unknown", "error"):
                    _program.Flags.Unknown = UnknownProcedureAction.Error;
                    break;
                case ("unknown", "warning"):
                    _program.Flags.Unknown = UnknownProcedureAction.Warning;
                    break;
                case ("unknown", "fail"):
                    _program.Flags.Unknown = UnknownProcedureAction.Fail;
                    break;
            }
        }
    }

    private static ParseResult IncludeError(string id, string message, SourceSpan span, string? fileName) =>
        new([], [new Diagnostic(id, DiagnosticSeverity.Error, message, span, fileName)]);

    private static string? ResolveSourcePath(string name, string? includingFile)
    {
        var directory = includingFile is null
            ? Directory.GetCurrentDirectory()
            : (Path.GetDirectoryName(Path.GetFullPath(includingFile)) ?? ".");

        foreach (var candidate in (string[])[name, name + ".pl"])
        {
            var absolute = Path.IsPathRooted(candidate) ? candidate : Path.Combine(directory, candidate);
            if (File.Exists(absolute))
            {
                return Path.GetFullPath(absolute);
            }
        }

        return null;
    }

    /// <summary>
    /// Consults <paramref name="text"/> and throws if it does not compile, with the diagnostics in the
    /// message.
    /// </summary>
    /// <remarks>
    /// This exists for generated facades: it keeps their loading path to one line and means the
    /// generated assembly needs only <c>DotProlog.Runtime</c> and <c>DotProlog.Compiler</c>, never
    /// <c>DotProlog.Syntax</c> for the diagnostic type.
    /// </remarks>
    /// <param name="text">Prolog source.</param>
    /// <param name="fileName">File name used in diagnostics.</param>
    /// <exception cref="PrologException">The source did not compile.</exception>
    public void ConsultOrThrow(string text, string fileName)
    {
        var loaded = ConsultText(text, fileName);
        if (!loaded.Success)
        {
            throw new PrologException($"{fileName} did not compile: {string.Join("; ", loaded.Diagnostics)}");
        }
    }

    /// <summary>
    /// Runs the directives and then the <c>initialization/1</c> goals collected by earlier consults,
    /// clearing the queue. A goal that merely fails produces a warning and does not stop the rest;
    /// a halt or uncaught Prolog exception stops the queue and discards all remaining goals.
    /// </summary>
    /// <remarks>
    /// A goal that consults a file queues that file's directives and initialization goals, since the
    /// machine cannot run them while it is busy. They run as soon as the goal ends, ahead of the goals
    /// already waiting, which is as close as a queue gets to running them inside the consult.
    /// </remarks>
    public RunResult RunPendingGoals() => DrainPendingGoals(failOnInitializationError: false);

    internal RunResult DrainPendingGoals(bool failOnInitializationError)
    {
        if (_preparationHalted)
        {
            _preparationHalted = false;
            ClearPendingGoals();
            return RunResult.Halted;
        }

        while (_pendingDirectives.Count > 0 || _pendingInitialization.Count > 0 || _pendingMainInitialization >= 0)
        {
            var directive = _pendingDirectives.Count > 0;
            int address;
            if (directive)
            {
                address = _pendingDirectives[0];
                _pendingDirectives.RemoveAt(0);
            }
            else if (_pendingInitialization.Count > 0)
            {
                address = _pendingInitialization[0];
                _pendingInitialization.RemoveAt(0);
            }
            else
            {
                address = _pendingMainInitialization;
                _pendingMainInitialization = -1;
            }

            var waiting = _pendingInitialization.Count;
            RunResult result;
            try
            {
                result = Machine.Run(address);
            }
            catch (PrologException)
            {
                // This drain has been abandoned. A later load must not run its
                // remaining directives, initialization goals or main goal.
                ClearPendingGoals();
                throw;
            }
            if (result == RunResult.Halted)
            {
                ClearPendingGoals();
                return result;
            }

            if (result == RunResult.Failure)
            {
                if (!directive && failOnInitializationError)
                {
                    ClearPendingGoals();
                    return RunResult.Failure;
                }
                Output.Write(directive ? "Warning: directive failed.\n" : "Warning: initialization goal failed.\n");
            }

            var queued = _pendingInitialization.Count - waiting;
            if (queued > 0)
            {
                var consulted = _pendingInitialization.GetRange(waiting, queued);
                _pendingInitialization.RemoveRange(waiting, queued);
                _pendingInitialization.InsertRange(0, consulted);
            }
        }

        return RunResult.Success;
    }

    /// <summary>Runs one generated source-position directive and any goals queued by runtime consultation.</summary>
    /// <remarks>Generated-code contract. Failure retains the ordinary directive warning policy.</remarks>
    public RunResult RunPreparationDirective(int address)
    {
        var result = ExecutePreparationDirective(address);
        if (result == RunResult.Halted)
        {
            return result;
        }

        var pending = RunPendingGoals();
        if (pending == RunResult.Halted)
        {
            _preparationHalted = true;
        }

        return pending == RunResult.Halted ? pending : result;
    }

    /// <summary>Runs generated initialization goals and drains goals queued by runtime consultation.</summary>
    /// <remarks>
    /// Generated-code contract. Initialization failure stops the sequence; halt stops it immediately and
    /// preserves the requested exit code. Ordinary consulted initialization keeps
    /// <see cref="RunPendingGoals"/>'s warning-and-continue policy.
    /// </remarks>
    public RunResult RunInitializers(IReadOnlyList<int> initialization)
    {
        ArgumentNullException.ThrowIfNull(initialization);
        var pending = RunPendingGoals();
        if (pending == RunResult.Halted)
        {
            return pending;
        }

        foreach (var target in initialization)
        {
            var result = Machine.Run(target);
            if (result != RunResult.Halted)
            {
                pending = RunPendingGoals();
                if (pending == RunResult.Halted)
                {
                    result = pending;
                }
            }

            if (result != RunResult.Success)
            {
                if (result == RunResult.Halted)
                {
                    ClearPendingGoals();
                }

                return result;
            }
        }

        return RunResult.Success;
    }

    private void ClearPendingGoals()
    {
        _pendingDirectives.Clear();
        _pendingInitialization.Clear();
        _pendingMainInitialization = -1;
    }

    private RunResult ExecutePreparationDirective(int address)
    {
        var result = Machine.Run(address);
        if (result == RunResult.Failure)
        {
            Output.Write("Warning: directive failed.\n");
        }
        else if (result == RunResult.Halted)
        {
            _preparationHalted = true;
        }

        return result;
    }

    /// <summary>
    /// Compiles <paramref name="goalText"/> into the program and returns the address to run it from,
    /// or -1 if it could not be compiled. The block stays in the program, so a goal that will be run
    /// repeatedly should be compiled once.
    /// </summary>
    /// <param name="goalText">A goal in Prolog syntax, with or without a trailing full stop.</param>
    /// <param name="diagnostics">Diagnostics raised while reading or compiling the goal.</param>
    public int CompileGoal(string goalText, out IReadOnlyList<Diagnostic> diagnostics) =>
        CompileGoal(goalText, out diagnostics, implementation: false);

    private int CompileGoal(string goalText, out IReadOnlyList<Diagnostic> diagnostics, bool implementation)
    {
        ArgumentNullException.ThrowIfNull(goalText);

        var parsed = ReadTerm(goalText);
        if (!parsed.Success || parsed.Clauses.Count == 0)
        {
            diagnostics = parsed.Diagnostics;
            return -1;
        }

        List<Diagnostic> compileDiagnostics = [];
        var compiler = new ClauseCompiler(
            Program,
            new ConstantPool(Program),
            compileDiagnostics,
            null,
            allowImplementationHelpers: implementation,
            sourceGoals: true
        );
        var address = compiler.Compile(new AtomTerm("$goal", parsed.Clauses[0].Span), parsed.Clauses[0]);
        diagnostics = compileDiagnostics;
        return address;
    }

    /// <summary>
    /// Compiles <paramref name="goalText"/> into a query a host can ask for answers.
    /// </summary>
    /// <remarks>
    /// The goal is wrapped as <c>'$bindings'(v(V1, …, Vn)), Goal</c>, which puts every variable of the
    /// goal into one term built before the goal's first choice point. That term therefore survives
    /// every backtrack the goal makes, and each answer can be read straight out of it.
    /// </remarks>
    /// <param name="goalText">A goal in Prolog syntax, with or without a trailing full stop.</param>
    /// <exception cref="PrologException">The goal could not be read or compiled.</exception>
    public PrologQuery Query(string goalText)
    {
        ArgumentNullException.ThrowIfNull(goalText);

        var parsed = ReadTerm(goalText);
        if (!parsed.Success || parsed.Clauses.Count == 0)
        {
            throw new PrologException($"The goal did not parse: {string.Join("; ", parsed.Diagnostics)}");
        }

        var goal = parsed.Clauses[0];
        Dictionary<string, int> slots = new(StringComparer.Ordinal);
        var variables = CollectNamedVariables(goal, slots);
        var body = goal;

        if (variables.Count > 0)
        {
            // The first occurrence already carries the name and source span.
            var holder = new CompoundTerm("v", variables, goal.Span);
            body = new CompoundTerm(",", [new CompoundTerm("$bindings", [holder], goal.Span), goal], goal.Span);
        }

        List<Diagnostic> diagnostics = [];
        var compiler = new ClauseCompiler(
            Program,
            new ConstantPool(Program),
            diagnostics,
            null,
            allowQueryBindings: true,
            sourceGoals: true,
            variableSlots: slots
        );
        var address = compiler.Compile(new AtomTerm("$query", goal.Span), body);

        if (address < 0)
            throw new PrologException($"The goal did not compile: {string.Join("; ", diagnostics)}");

        // Detached answers share only the names, never the source terms.
        var names = variables.Count == 0 ? [] : new string[variables.Count];
        for (var i = 0; i < variables.Count; i++)
            names[i] = variables[i].Name;
        return new PrologQuery(this, address, names);
    }

    /// <summary>Collects named variables in first-occurrence order. Only the reader needs occurrence counts.</summary>
    private static List<VariableTerm> CollectNamedVariables(
        SyntaxTerm goal,
        Dictionary<string, int> seen,
        bool countOccurrences = false
    )
    {
        List<VariableTerm> order = [];
        List<SyntaxTerm> pending = [goal];

        while (pending.Count > 0)
        {
            var term = pending[^1];
            pending.RemoveAt(pending.Count - 1);

            switch (term)
            {
                // '_' is deliberately not reported: each occurrence is a different variable.
                case VariableTerm { IsAnonymous: false } variable:
                    if (seen.TryAdd(variable.Name, 1))
                        order.Add(variable);
                    else if (countOccurrences)
                        seen[variable.Name]++;

                    break;

                case CompoundTerm compound:
                    for (var i = compound.Arity - 1; i >= 0; i--)
                    {
                        pending.Add(compound.Arguments[i]);
                    }

                    break;

                default:
                    break;
            }
        }

        return order;
    }

    /// <summary>Proves <paramref name="goalText"/>, read as a single term, and reports the outcome.</summary>
    /// <param name="goalText">A goal in Prolog syntax, with or without a trailing full stop.</param>
    /// <param name="diagnostics">Diagnostics raised while reading or compiling the goal.</param>
    public RunResult RunGoal(string goalText, out IReadOnlyList<Diagnostic> diagnostics)
    {
        var address = CompileGoal(goalText, out diagnostics);
        return address < 0 ? RunResult.Failure : Machine.Run(address);
    }

    internal RunResult RunImplementationGoal(string goalText, out IReadOnlyList<Diagnostic> diagnostics)
    {
        var address = CompileGoal(goalText, out diagnostics, implementation: true);
        if (address < 0)
        {
            return RunResult.Failure;
        }

        var previous = Machine.AllowImplementationGoals;
        Machine.AllowImplementationGoals = true;
        try
        {
            return Machine.Run(address);
        }
        finally
        {
            Machine.AllowImplementationGoals = previous;
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// This is the meta-called-control path. The anonymous clause receives the original live
    /// variables as arguments, so compiling the body in place preserves both aliasing and ISO cut
    /// scope without adding control state to the runtime machine. The compiled code depends only on
    /// the goal's shape with variables numbered by first occurrence, so one clause per shape is
    /// cached: anonymous control code stays pinned, and recompiling the same shape on every
    /// meta-call would grow it without bound.
    /// </remarks>
    public int CompileControlGoal(
        Machine machine,
        Cell goal,
        Span<Cell> arguments,
        out int argumentCount,
        bool implementationResolved = false
    )
    {
        ArgumentNullException.ThrowIfNull(machine);

        var allowImplementationHelpers = implementationResolved || machine.AllowImplementationGoals;
        var key = (allowImplementationHelpers ? "R" : "U") + ControlGoalKey(machine, goal, out var goalVariables);

        if (_controlGoals.TryGetValue(key, out var cached))
        {
            for (var i = 0; i < cached.ArgumentCount; i++)
            {
                arguments[i] = goalVariables[i];
            }

            argumentCount = cached.ArgumentCount;
            return cached.Address;
        }

        var variables = new Dictionary<string, Cell>(StringComparer.Ordinal);
        var body = TermReifier.ToControlSyntax(machine, goal, variables);
        Dictionary<string, int> slots = new(StringComparer.Ordinal);
        var named = CollectNamedVariables(body, slots);

        if (named.Count >= Machine.ArgumentRegisterCount || named.Count > arguments.Length)
        {
            throw PrologErrors.Representation(machine, "max_arity");
        }

        RequireLowerableDepth(machine, body);
        for (var i = 0; i < named.Count; i++)
            arguments[i] = variables[named[i].Name];

        SyntaxTerm head =
            named.Count == 0
                ? new AtomTerm("$meta_control", SourceSpan.None)
                : new CompoundTerm("$meta_control", named, SourceSpan.None);

        List<Diagnostic> diagnostics = [];
        var compiler = new ClauseCompiler(
            Program,
            new ConstantPool(Program),
            diagnostics,
            null,
            allowImplementationHelpers: allowImplementationHelpers,
            sourceGoals: true,
            variableSlots: slots
        );
        var address = compiler.Compile(head, body);
        argumentCount = named.Count;

        if (address < 0)
        {
            if (
                diagnostics.Any(diagnostic => diagnostic.Id == CompilerDiagnosticIds.StrictIsoViolation)
                && StrictControlError(machine, body) is { } strictError
            )
            {
                throw strictError;
            }

            throw PrologErrors.Type(machine, "callable", goal);
        }

        if (_controlGoals.Count < ControlGoalCacheLimit)
        {
            _controlGoals[key] = (address, named.Count);
        }

        return address;
    }

    private PrologException? StrictControlError(Machine machine, SyntaxTerm goal)
    {
        List<SyntaxTerm> pending = [goal];
        while (pending.Count > 0)
        {
            var current = pending[^1];
            pending.RemoveAt(pending.Count - 1);
            if (current is not (AtomTerm or CompoundTerm))
            {
                continue;
            }

            var name = current is AtomTerm atom ? atom.Name : ((CompoundTerm)current).Name;
            var arity = current is CompoundTerm compound ? compound.Arity : 0;
            var functor = Program.Symbols.InternFunctor(name, arity);
            if (name == "*->" && arity == 2 || name.StartsWith('$') && name != "$meta_control")
            {
                return PrologErrors.Permission(machine, "access", "implementation_specific_feature", functor);
            }

            if (current is not CompoundTerm control || name == "call")
            {
                continue;
            }

            if ((arity == 2 && name is "," or ";" or "->" or "*->") || (arity == 1 && name == "\\+"))
            {
                for (var i = control.Arity - 1; i >= 0; i--)
                {
                    pending.Add(control.Arguments[i]);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Builds the cache key for a meta-called control term — its structure with constants by
    /// interned identity and variables numbered by first occurrence — and collects those variables
    /// in the same order <see cref="CollectNamedVariables"/> reaches them in the reified goal.
    /// </summary>
    private const byte ControlPosition = 0;
    private const byte LeafPosition = 1;
    private const byte LeavingPosition = 2;

    // The key walks the goal exactly as TermReifier.ToControlSyntax does — depth-first, left to
    // right, one ordinal per distinct cell address, structures in leaf positions abstracted the
    // same way variables are — so the variable list stays aligned with the compiled head's
    // first-occurrence argument order.
    private static string ControlGoalKey(Machine machine, Cell goal, out List<Cell> variables)
    {
        var key = new System.Text.StringBuilder();
        Dictionary<int, int> ordinals = [];
        HashSet<int> active = [];
        variables = [];
        List<(Cell Cell, byte Position)> work = [(goal, ControlPosition)];

        while (work.Count > 0)
        {
            (var source, var position) = work[^1];
            work.RemoveAt(work.Count - 1);

            if (position == LeavingPosition)
            {
                active.Remove(source.Index);
                key.Append(')');
                continue;
            }

            var cell = machine.Dereference(source);
            switch (cell.Tag)
            {
                case CellTag.Reference:
                    AppendOrdinal(key, cell, ordinals, variables);
                    break;

                case CellTag.Atom:
                    key.Append('a').Append(cell.Index).Append(',');
                    break;

                case CellTag.Integer:
                    key.Append('i').Append(cell.Integer).Append(',');
                    break;

                case CellTag.BigInteger:
                    key.Append('b').Append(cell.Index).Append(',');
                    break;

                case CellTag.Rational:
                    key.Append('q').Append(cell.Index).Append(',');
                    break;

                case CellTag.Float:
                    key.Append('f').Append(cell.Index).Append(',');
                    break;

                case CellTag.Structure:
                {
                    // A structure filling a leaf-goal argument travels through a register like a
                    // variable, so it is abstracted rather than walked; a cyclic term there is
                    // legal because it is never reified.
                    if (position == LeafPosition)
                    {
                        AppendOrdinal(key, cell, ordinals, variables);
                        break;
                    }

                    // A rational control skeleton cannot be reified into finite syntax; reject it
                    // with a catchable error rather than looping here or overflowing later.
                    if (!active.Add(cell.Index))
                    {
                        throw PrologErrors.Representation(machine, "cyclic_term");
                    }

                    var functorId = machine.HeapAt(cell.Index).Index;
                    var functor = machine.Symbols.GetFunctor(functorId);
                    var control = machine.IsControlGoal(cell);

                    key.Append(control ? 'c' : 's').Append(functorId).Append('(');
                    work.Add((cell, LeavingPosition));
                    for (var i = functor.Arity; i >= 1; i--)
                    {
                        work.Add((machine.HeapAt(cell.Index + i), control ? ControlPosition : LeafPosition));
                    }

                    break;
                }

                default:
                    key.Append(cell.ToString()).Append(',');
                    break;
            }
        }

        return key.ToString();
    }

    private static void AppendOrdinal(
        System.Text.StringBuilder key,
        Cell cell,
        Dictionary<int, int> ordinals,
        List<Cell> variables
    )
    {
        if (!ordinals.TryGetValue(cell.Index, out var ordinal))
        {
            ordinal = variables.Count;
            ordinals[cell.Index] = ordinal;
            variables.Add(cell);
        }

        key.Append('V').Append(ordinal).Append(',');
    }

    /// <inheritdoc />
    /// <remarks>
    /// This is the <c>assertz/1</c> path. It compiles into the same program the goal is running from,
    /// and the dispatch loop refreshes its cached arrays after every builtin. Public compilation
    /// stays pinned; assertion can request ownership of private code before publishing a clause.
    /// </remarks>
    public int CompileClause(Machine machine, Cell clause, out int functorId) =>
        CompileClause(machine, clause, out functorId, false, out _);

    int IReclaimableClauseCompiler.CompileDynamicClause(
        Machine machine,
        Cell clause,
        out int functorId,
        out DynamicCodeBlock storage
    ) => CompileClause(machine, clause, out functorId, true, out storage);

    Cell IGrammarRuleExpander.ExpandGrammarRule(Machine machine, Cell rule)
    {
        var grammar = (CompoundTerm)TermReifier.ToSyntax(machine, rule);
        ExpandGrammarRule(machine, rule, grammar, out var head, out var body);
        // Reject controls before the database could interpret an expanded :/2
        // as a qualification and its two list arguments as a module and head.
        if (head is CompoundTerm expanded && IsoLanguageProfile.IsControlConstruct(expanded.Name, expanded.Arity))
        {
            var target = machine.Symbols.InternFunctor(expanded.Name, expanded.Arity);
            throw PrologErrors.Permission(machine, "modify", "static_procedure", target);
        }

        Dictionary<string, Cell> variables = [];
        return machine.CreateStructure(
            machine.Symbols.InternFunctor(":-", 2),
            [TermReifier.ToHeap(machine, head, variables), TermReifier.ToHeap(machine, body, variables)]
        );
    }

    private void ExpandGrammarRule(Machine machine, Cell whole, CompoundTerm grammar, out SyntaxTerm head, out SyntaxTerm body)
    {
        RequireLowerableDepth(machine, grammar.Arguments[1]);
        if (!DcgTranslator.TryTranslate(grammar, [], null, Program.LanguageMode, out head, out body))
        {
            throw PrologErrors.Type(machine, "callable", whole);
        }
    }

    private int CompileClause(Machine machine, Cell clause, out int functorId, bool reclaimableCode, out DynamicCodeBlock storage)
    {
        storage = default;
        ArgumentNullException.ThrowIfNull(machine);

        // The clause is inspected as cells before it is reified, because an error raised here has
        // to name the offending part of the term the program passed, and catch/3 can only unify
        // against a term the machine built.
        var whole = machine.Dereference(clause);
        if (whole.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        var headCell = whole;
        Cell bodyCell = default;
        var hasBody = false;
        var rule2 = machine.Symbols.InternFunctor(":-", 2);

        if (whole.Tag == CellTag.Structure && machine.HeapAt(whole.Index).Index == rule2)
        {
            headCell = machine.Dereference(machine.HeapAt(whole.Index + 1));
            bodyCell = machine.Dereference(machine.HeapAt(whole.Index + 2));
            hasBody = true;
        }

        if (headCell.Tag == CellTag.Reference)
        {
            throw PrologErrors.Instantiation(machine);
        }

        if (headCell.Tag is not (CellTag.Atom or CellTag.Structure))
        {
            throw PrologErrors.Type(machine, "callable", headCell);
        }

        if (hasBody && bodyCell.Tag is not (CellTag.Reference or CellTag.Atom or CellTag.Structure))
        {
            throw PrologErrors.Type(machine, "callable", bodyCell);
        }

        var term = TermReifier.ToSyntax(machine, clause);
        var head = term;
        SyntaxTerm? body = null;
        List<Diagnostic> diagnostics = [];

        // A host can also pass a grammar rule directly to CompileClause.
        if (term is CompoundTerm { Name: "-->", Arity: 2 } grammarRule)
        {
            ExpandGrammarRule(machine, whole, grammarRule, out head, out body);
        }
        else if (term is CompoundTerm { Name: ":-", Arity: 2 } rule)
        {
            head = rule.Arguments[0];
            body = rule.Arguments[1];
        }

        var compiledHeadName = head switch
        {
            AtomTerm atom => atom.Name,
            CompoundTerm compound => compound.Name,
            _ => string.Empty,
        };
        var allowImplementationHelpers = machine.AllowImplementationGoals;
        if (
            body is not null
            && ModuleProcedureName.IsModuleQualified(compiledHeadName)
            && ModuleProcedureName.TryDecode(compiledHeadName, out var module, out var sourceName)
        )
        {
            // Resolve recursion locally. DatabaseBuiltins publishes the definition only
            // after the new clause has compiled and joined the dynamic procedure.
            var arity = head is CompoundTerm compound ? compound.Arity : 0;
            var indicator = new PredicateIndicator(sourceName, arity);
            RequireLowerableDepth(machine, body);
            // Check source names before resolution, as the loader does. Resolution
            // itself introduces private calls such as $phrase for public goals.
            var reserved = false;
            var resolver = new ModuleResolver(
                _modules,
                module,
                [indicator],
                Program,
                reservedName: Program.LanguageMode == PrologLanguageMode.StrictIso && !allowImplementationHelpers
                    ? _ => reserved = true
                    : null
            );
            body = resolver.ResolveGoal(body);
            if (reserved)
            {
                throw PrologErrors.Type(machine, "callable", hasBody ? bodyCell : whole);
            }
            allowImplementationHelpers = true;
        }

        if (body is not null)
        {
            RequireLowerableDepth(machine, body);
        }

        functorId = head switch
        {
            AtomTerm atom => Program.Symbols.InternFunctor(atom.Name, 0),
            CompoundTerm compound => Program.Symbols.InternFunctor(compound.Name, compound.Arity),
            _ => throw PrologErrors.Type(machine, "callable", headCell),
        };

        var compiler = new ClauseCompiler(
            Program,
            reclaimableCode ? null : new ConstantPool(Program),
            diagnostics,
            null,
            allowImplementationHelpers: allowImplementationHelpers,
            reclaimableCode: reclaimableCode,
            sourceGoals: !ModuleProcedureName.IsModuleQualified(compiledHeadName)
        );
        var address = compiler.Compile(head, body);
        storage = compiler.CodeStorage;

        // ISO 8.9.1.3: a body that is not callable is type_error(callable, Body). Anything else the
        // compiler rejects is reported the same way, since the body is what could not be compiled.
        return address < 0 ? throw PrologErrors.Type(machine, "callable", hasBody ? bodyCell : whole) : address;
    }

    /// <summary>
    /// Rejects a term a running program built too deeply for the walks that lower it recursively.
    /// Reader output already fits this budget; anything deeper arrives at run time, and an error
    /// ball is recoverable where a stack overflow would end the host process.
    /// </summary>
    private static void RequireLowerableDepth(Machine machine, SyntaxTerm body)
    {
        if (RuntimeTermDepth.Nesting(body) > TermReader.MaxNestingDepth)
        {
            throw PrologErrors.Resource(machine, "stack");
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Directives in a file consulted at run time cannot execute immediately, because the machine is
    /// already running a goal and is not re-entrant. They are queued and run by the next call to
    /// <see cref="RunPendingGoals"/>.
    /// </remarks>
    public void ConsultFile(Machine machine, string path)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(path);

        var resolved =
            ResolveSourcePath(path, null)
            ?? throw ExistenceError(machine, "source_sink", Cell.Atom(machine.Symbols.InternAtom(path)));
        ConsultResolvedFile(machine, ResolveFile(resolved));
    }

    private void ConsultResolvedFile(Machine machine, SourceFile source)
    {
        var loaded = ConsultDependency(source, 0);
        if (!loaded.Success)
        {
            throw SyntaxError(machine, $"{source.Name}: {string.Join("; ", loaded.Diagnostics)}");
        }
    }

    /// <inheritdoc />
    public void EnsureLoadedFile(Machine machine, string path)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(path);

        var resolved =
            ResolveSourcePath(path, null)
            ?? throw ExistenceError(machine, "source_sink", Cell.Atom(machine.Symbols.InternAtom(path)));
        var source = ResolveFile(resolved);
        if (NeedsEnsureLoaded(source))
            ConsultResolvedFile(machine, source);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Text is pulled a line at a time until the lexer finds a clause terminator, so a term can be
    /// read from a console as soon as it is complete rather than after the input ends. Whatever
    /// follows the terminator stays in the buffer, which belongs to the stream.
    /// </remarks>
    public bool TryReadTerm(
        Machine machine,
        TextReader input,
        ref string buffer,
        out Cell term,
        out Cell variableNames,
        out Cell variables,
        out Cell singletons
    ) =>
        TryReadTerm(
            machine,
            input,
            ref buffer,
            Program.UserReaderState.Operators,
            Program.UserReaderState.CharacterConversions,
            Program.UserReaderState.Flags,
            out term,
            out variableNames,
            out variables,
            out singletons
        );

    /// <inheritdoc />
    public bool TryReadTerm(
        Machine machine,
        TextReader input,
        ref string buffer,
        OperatorTable operators,
        CharacterConversionTable characterConversions,
        PrologFlags flags,
        out Cell term,
        out Cell variableNames,
        out Cell variables,
        out Cell singletons
    )
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(operators);
        ArgumentNullException.ThrowIfNull(characterConversions);
        ArgumentNullException.ThrowIfNull(flags);

        term = default;
        variableNames = Cell.Atom(machine.Symbols.EmptyList);
        variables = Cell.Atom(machine.Symbols.EmptyList);
        singletons = Cell.Atom(machine.Symbols.EmptyList);

        var incremental = new IncrementalTermInput(buffer, characterConversions, flags);
        while (true)
        {
            var end = incremental.FindClauseEnd();
            if (end >= 0)
            {
                var text = incremental.Take(end, out buffer);
                return ReifyReadTerm(
                    machine,
                    text,
                    operators,
                    characterConversions,
                    flags,
                    out term,
                    out variableNames,
                    out variables,
                    out singletons
                );
            }

            var chunk = ReadLinePreservingTerminator(input);
            if (chunk is not null)
            {
                incremental.Append(chunk);
                continue;
            }

            end = incremental.FindClauseEndAtEndOfInput();
            if (end >= 0)
            {
                var text = incremental.Take(end, out buffer);
                return ReifyReadTerm(
                    machine,
                    text,
                    operators,
                    characterConversions,
                    flags,
                    out term,
                    out variableNames,
                    out variables,
                    out singletons
                );
            }

            // What is left at end of input is either nothing, which is end_of_file, or a clause
            // missing its terminator. Reading the incomplete text as if it were whole would
            // quietly return a prefix of what the file says.
            var blank = ClauseScanner.IsBlank(incremental.RemainingText(), characterConversions, flags);
            buffer = string.Empty;

            return blank ? false : throw SyntaxError(machine, "unexpected_end_of_file");
        }
    }

    private static bool ReifyReadTerm(
        Machine machine,
        string text,
        OperatorTable operators,
        CharacterConversionTable characterConversions,
        PrologFlags flags,
        out Cell term,
        out Cell variableNames,
        out Cell variables,
        out Cell singletons
    )
    {
        var parsed = TermReader.ReadTerm(text, operators: operators, characterConversions: characterConversions, flags: flags);
        if (!parsed.Success || parsed.Clauses.Count == 0)
        {
            var error = parsed.Diagnostics.Count > 0 ? parsed.Diagnostics[0] : null;
            throw error?.RepresentationLimit is { } limit
                ? PrologErrors.Representation(machine, limit)
                : SyntaxError(machine, error?.Id ?? "cannot_start_term");
        }

        Dictionary<string, Cell> namedVariables = [];
        List<Cell> variableOrder = [];
        term = TermReifier.ToHeap(
            machine,
            TermNormalizer.Normalize(parsed.Clauses[0], flags.DoubleQuotes, flags.CodePointCharacters),
            namedVariables,
            variableOrder
        );

        // Only named variables are reported, and in the order the reader met them, so that
        // variable_names/1 and singletons/1 read the way the source does.
        List<Cell> pairs = [];
        List<Cell> singletonPairs = [];
        var equals = machine.Symbols.InternFunctor("=", 2);
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach (var named in CollectNamedVariables(parsed.Clauses[0], counts, countOccurrences: true))
        {
            if (namedVariables.TryGetValue(named.Name, out var variable))
            {
                var pair = machine.CreateStructure(equals, [Cell.Atom(machine.Symbols.InternAtom(named.Name)), variable]);
                pairs.Add(pair);

                if (counts[named.Name] == 1)
                {
                    singletonPairs.Add(pair);
                }
            }
        }

        variableNames = machine.CreateList(pairs.ToArray(), Cell.Atom(machine.Symbols.EmptyList));
        variables = machine.CreateList(variableOrder.ToArray(), Cell.Atom(machine.Symbols.EmptyList));
        singletons = machine.CreateList(singletonPairs.ToArray(), Cell.Atom(machine.Symbols.EmptyList));
        return true;
    }

    private sealed class IncrementalTermInput
    {
        private const string SymbolCharacters = "+-*/\\^<>=~:.?@#&$";

        private readonly System.Text.StringBuilder _text = new();
        private readonly CharacterConversionTable _characterConversions;
        private readonly PrologFlags _flags;
        private int _position;
        private ScanState _state;
        private char _quote;
        private int _numberStart;

        internal IncrementalTermInput(string text, CharacterConversionTable characterConversions, PrologFlags flags)
        {
            _text.Append(text);
            _characterConversions = characterConversions;
            _flags = flags;
        }

        internal void Append(string text) => _text.Append(text);

        internal string RemainingText() => _text.ToString();

        internal string Take(int end, out string remainder)
        {
            remainder = _text.ToString(end, _text.Length - end);
            return _text.ToString(0, end);
        }

        internal int FindClauseEndAtEndOfInput()
        {
            var end = FindClauseEnd();
            return end >= 0 ? end : ClauseScanner.FindClauseEnd(_text.ToString(), _characterConversions, _flags);
        }

        internal int FindClauseEnd()
        {
            while (_position < _text.Length)
            {
                switch (_state)
                {
                    case ScanState.Quoted:
                        if (ReadQuotedCharacter())
                        {
                            continue;
                        }

                        return -1;

                    case ScanState.QuoteEscape:
                        _position++;
                        _state = ScanState.Quoted;
                        continue;

                    case ScanState.LineComment:
                    {
                        var code = ConvertedAt(_position, out var width);
                        if (width == 0)
                        {
                            return -1;
                        }

                        _position += width;
                        if (code == '\n')
                        {
                            _state = ScanState.Normal;
                        }

                        continue;
                    }

                    case ScanState.BlockComment:
                    {
                        var code = ConvertedAt(_position, out var width);
                        if (width == 0)
                        {
                            return -1;
                        }

                        if (code == '*')
                        {
                            if (!TryConvertedAt(_position + width, out var next, out var nextWidth) || nextWidth == 0)
                            {
                                return -1;
                            }

                            if (next == '/')
                            {
                                _position += width + nextWidth;
                                _state = ScanState.Normal;
                                continue;
                            }
                        }

                        _position += width;
                        continue;
                    }

                    case ScanState.CharacterCode:
                        if (ReadCharacterCode())
                        {
                            continue;
                        }

                        return -1;

                    case ScanState.CharacterCodeEscape:
                        _position++;
                        _state = ScanState.Normal;
                        continue;

                    case ScanState.Number:
                    {
                        var code = ConvertedAt(_position, out var width);
                        if (code == '.')
                        {
                            if (!TryConvertedAt(_position + width, out var next, out _) || next < 0)
                            {
                                return -1;
                            }

                            if (next is >= '0' and <= '9')
                            {
                                _position += width;
                                continue;
                            }

                            _state = ScanState.Symbol;
                            continue;
                        }

                        if (_text[_position] == '\'' && _position == _numberStart + 1 && ConvertedAt(_numberStart, out _) == '0')
                        {
                            if (!TryCharacterCodeStart(_position, out var starts))
                            {
                                return -1;
                            }

                            if (starts)
                            {
                                _position++;
                                _state = ScanState.CharacterCode;
                                continue;
                            }
                        }

                        if (code is >= '0' and <= '9' || code == '_' || code is >= 'A' and <= 'Z' || code is >= 'a' and <= 'z')
                        {
                            _position += width;
                            continue;
                        }

                        _state = ScanState.Normal;
                        continue;
                    }

                    case ScanState.Symbol:
                    {
                        var code = ConvertedAt(_position, out var width);
                        if (!IsSymbol(code))
                        {
                            _state = ScanState.Normal;
                            continue;
                        }

                        if (code != '.')
                        {
                            _position += width;
                            continue;
                        }

                        if (!TryConvertedAt(_position + width, out var next, out var nextWidth) || nextWidth == 0)
                        {
                            return -1;
                        }

                        if (!IsSymbol(next) && (IsLayout(next) || next == '%'))
                        {
                            var candidate = _position + width;
                            var confirmed = ClauseScanner.FindClauseEnd(_text.ToString(), _characterConversions, _flags);
                            if (confirmed >= 0)
                            {
                                return confirmed;
                            }

                            _position = candidate;
                            _state = ScanState.Normal;
                            continue;
                        }

                        _position += width;
                        continue;
                    }

                    default:
                    {
                        var code = ConvertedAt(_position, out var width);
                        if (width == 0)
                        {
                            return -1;
                        }

                        if (IsLayout(code))
                        {
                            _position += width;
                            continue;
                        }

                        if (code == '%')
                        {
                            _position += width;
                            _state = ScanState.LineComment;
                            continue;
                        }

                        if (code == '/')
                        {
                            if (!TryConvertedAt(_position + width, out var next, out var nextWidth) || nextWidth == 0)
                            {
                                return -1;
                            }

                            if (next == '*')
                            {
                                _position += width + nextWidth;
                                _state = ScanState.BlockComment;
                                continue;
                            }
                        }

                        var raw = _text[_position];
                        if (raw is '\'' or '"' or '`')
                        {
                            _position++;
                            _quote = raw;
                            _state = ScanState.Quoted;
                            continue;
                        }

                        if (code is >= '0' and <= '9')
                        {
                            _numberStart = _position;
                            _position += width;
                            _state = ScanState.Number;
                            continue;
                        }

                        if (IsSymbol(code))
                        {
                            _state = ScanState.Symbol;
                            continue;
                        }

                        _position += width;
                        continue;
                    }
                }
            }

            return -1;
        }

        private bool ReadQuotedCharacter()
        {
            var current = _text[_position];
            if (current == '\\')
            {
                _position++;
                _state = ScanState.QuoteEscape;
                return true;
            }

            if (current != _quote)
            {
                _position++;
                return true;
            }

            if (_position + 1 >= _text.Length)
            {
                return false;
            }

            if (_text[_position + 1] == _quote)
            {
                _position += 2;
                return true;
            }

            _position++;
            _state = ScanState.Normal;
            return true;
        }

        private bool ReadCharacterCode()
        {
            var current = _text[_position];
            if (current == '\'')
            {
                if (_position + 1 >= _text.Length)
                {
                    return false;
                }

                _position += 2;
                _state = ScanState.Normal;
                return true;
            }

            if (current == '\\')
            {
                _position++;
                _state = ScanState.CharacterCodeEscape;
                return true;
            }

            var width =
                _flags.CodePointCharacters
                && char.IsHighSurrogate(current)
                && _position + 1 < _text.Length
                && char.IsLowSurrogate(_text[_position + 1])
                    ? 2
                    : 1;
            _position += width;
            _state = ScanState.Normal;
            return true;
        }

        private bool TryCharacterCodeStart(int quote, out bool starts)
        {
            starts = false;
            if (quote + 1 >= _text.Length)
            {
                return false;
            }

            var next = _text[quote + 1];
            if (next is not ('\'' or '\\'))
            {
                starts = true;
                return true;
            }

            if (quote + 2 >= _text.Length)
            {
                return false;
            }

            starts = next == '\'' ? _text[quote + 2] == '\'' : _text[quote + 2] != '\n';
            return true;
        }

        private int ConvertedAt(int position, out int width)
        {
            TryConvertedAt(position, out var code, out width);
            return code;
        }

        private bool TryConvertedAt(int position, out int code, out int width)
        {
            code = -1;
            width = 1;
            if (position < 0 || position >= _text.Length)
            {
                return false;
            }

            var current = _text[position];
            code = current;
            if (current is '\'' or '"' or '`')
            {
                return true;
            }

            if (_flags.CodePointCharacters && char.IsHighSurrogate(current))
            {
                if (position + 1 >= _text.Length)
                {
                    width = 0;
                    return true;
                }

                if (char.IsLowSurrogate(_text[position + 1]))
                {
                    code = char.ConvertToUtf32(current, _text[position + 1]);
                    width = 2;
                }
            }

            if (_flags.CodePointCharacters && char.IsSurrogate(current))
            {
                return true;
            }

            if (_flags.CharConversion)
            {
                code = _characterConversions.Convert(code);
            }

            return true;
        }

        private bool IsLayout(int code) =>
            code >= 0
            && (
                _flags.CodePointCharacters
                    ? code <= char.MaxValue
                        ? char.IsWhiteSpace((char)code)
                        : System.Text.Rune.IsWhiteSpace(new System.Text.Rune(code))
                    : code is ' ' or '\t' or '\n' or '\v' or '\f' or '\r'
            );

        private static bool IsSymbol(int code) =>
            code >= 0 && code <= char.MaxValue && SymbolCharacters.Contains((char)code, StringComparison.Ordinal);

        private enum ScanState
        {
            Normal,
            Quoted,
            QuoteEscape,
            LineComment,
            BlockComment,
            Number,
            CharacterCode,
            CharacterCodeEscape,
            Symbol,
        }
    }

    private static string? ReadLinePreservingTerminator(TextReader input)
    {
        var chunk = new System.Text.StringBuilder();

        while (true)
        {
            var value = input.Read();
            if (value < 0)
            {
                return chunk.Length == 0 ? null : chunk.ToString();
            }

            var character = (char)value;
            chunk.Append(character);
            if (character is '\r' or '\n')
            {
                return chunk.ToString();
            }
        }
    }

    /// <summary>
    /// Builds a catchable <c>error(syntax_error(What), _)</c>, so that a program reading terms from
    /// a file it does not control can handle a bad one rather than being stopped by it.
    /// </summary>
    private static PrologException SyntaxError(Machine machine, string what)
    {
        var formal = machine.CreateStructure(
            machine.Symbols.InternFunctor("syntax_error", 1),
            [Cell.Atom(machine.Symbols.InternAtom(what))]
        );

        var error = machine.CreateStructure(machine.Symbols.InternFunctor("error", 2), [formal, machine.CreateVariable()]);
        return machine.CreateBall(error, $"syntax_error({what})");
    }

    /// <summary>Builds a catchable <c>error(existence_error(Kind, Culprit), _)</c>.</summary>
    private static PrologException ExistenceError(Machine machine, string kind, Cell culprit)
    {
        var formal = machine.CreateStructure(
            machine.Symbols.InternFunctor("existence_error", 2),
            [Cell.Atom(machine.Symbols.InternAtom(kind)), culprit]
        );

        var error = machine.CreateStructure(machine.Symbols.InternFunctor("error", 2), [formal, machine.CreateVariable()]);
        return machine.CreateBall(error, $"existence_error({kind}, {TermWriter.ToDisplayString(machine, culprit)})");
    }
}
