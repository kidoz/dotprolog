using System.Text.Json.Nodes;
using DotProlog.CodeGen.CSharp;
using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.LanguageServer;

// Each instance is confined to one analysis worker. Forks share only completed, read-only results.
internal sealed partial class DocumentWorkspace(PrologLanguageMode mode, ProjectConfiguration? project = null)
{
    private readonly Dictionary<string, DocumentSnapshot> _documents = new(DocumentSnapshot.KeyComparer);
    private Dictionary<string, WorkspaceAnalysis> _analyses = new(DocumentSnapshot.KeyComparer);
    private Dictionary<string, DiagnosticPublication> _published = new(DocumentSnapshot.KeyComparer);

    private Dictionary<string, SourceOutline> _outlines = new(DocumentSnapshot.KeyComparer);
    private CancellationToken _analysisCancellation;
    private ReferenceIndex _references = new();

    internal bool EditConfigurationCurrent { get; set; } = true;

    private ReferenceIndex? CurrentReferences =>
        EditConfigurationCurrent && Contracts?.DeclarationsComplete == true ? _references : null;

    internal JsonArray InlayHints(
        string uri,
        int startLine,
        int startCharacter,
        int endLine,
        int endCharacter,
        bool interactive = false
    )
    {
        JsonArray hints = [];
        if (!_outlines.TryGetValue(DocumentSnapshot.Key(uri), out var outline) || outline.FieldArguments.Count == 0)
            return hints;
        var positions = outline.Positions;
        if (positions.Offset(startLine, startCharacter) is not { } start)
            return hints;
        var end = positions.Offset(endLine, endCharacter) ?? outline.Text.Length;
        // The editor requests small visible ranges, including near the end of long lists.
        var fields = outline.FieldArguments;
        var low = 0;
        var high = fields.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (fields[middle].Argument.Start < start)
                low = middle + 1;
            else
                high = middle;
        }
        var contracts = Contracts;
        var references = CurrentReferences;
        // A visible list can repeat the same property many times. Format it once per request.
        Dictionary<SourceOutline.FieldLabel, string> tooltips = new(ReferenceEqualityComparer.Instance);
        for (var index = low; index < fields.Count && fields[index].Argument.Start < end; index++)
        {
            var (argument, field) = fields[index];
            if (!tooltips.TryGetValue(field, out var tooltip))
            {
                tooltip = ContractHover.FormatField(
                    field.Tooltip,
                    references?.FieldCount(field.File, field.Name),
                    markdown: false
                );
                tooltips.Add(field, tooltip);
            }
            var hint = new JsonObject
            {
                ["position"] = positions.Position(argument.Start),
                ["kind"] = 2, // InlayHintKind.Parameter
                ["paddingRight"] = true,
            };
            if (interactive && contracts is not null)
                hint["label"] = contracts.FieldLabel(field, tooltip);
            else
            {
                hint["label"] = field.Property + ":";
                hint["tooltip"] = tooltip;
            }
            hints.Add((JsonNode)hint);
        }
        return hints;
    }

    // Clients already recompute on source edits. A change to a contract or another
    // compilation unit can also change the labels in an unchanged open source.
    internal bool NeedsInlayHintRefresh(DocumentWorkspace previous)
    {
        var references = CurrentReferences;
        var priorReferences = previous.CurrentReferences;
        HashSet<SourceOutline.FieldLabel> compared = new(ReferenceEqualityComparer.Instance);
        foreach (var (file, document) in _documents)
        {
            if (!previous._documents.TryGetValue(file, out var before) || before.Version != document.Version)
                continue;
            var current = _outlines.GetValueOrDefault(file)?.FieldArguments;
            var old = previous._outlines.GetValueOrDefault(file)?.FieldArguments;
            if ((current?.Count ?? 0) != (old?.Count ?? 0) || current is { Count: > 0 } && !current.SequenceEqual(old!))
                return true;
            if (current is null || ReferenceEquals(references, priorReferences))
                continue;
            // An edit elsewhere can change only the count on an otherwise identical hint.
            foreach (var (_, field) in current)
                if (
                    compared.Add(field)
                    && references?.FieldCount(field.File, field.Name) != priorReferences?.FieldCount(field.File, field.Name)
                )
                    return true;
        }
        return false;
    }

    internal JsonArray CodeLenses(string uri, ReferenceLenses enabled = ReferenceLenses.All)
    {
        var file = DocumentSnapshot.Key(uri);
        return _documents.TryGetValue(file, out var document) && EditConfigurationCurrent
            ? Contracts?.CodeLenses(file, document, _references, enabled) ?? []
            : [];
    }

    internal bool NeedsCodeLensRefresh(DocumentWorkspace previous, ReferenceLenses enabled)
    {
        foreach (var (file, document) in _documents)
            if (
                previous._documents.TryGetValue(file, out var before)
                && before.Version == document.Version
                && !Counts(this, file).SequenceEqual(Counts(previous, file))
            )
                return true;
        return false;

        IEnumerable<ContractIndex.Lens> Counts(DocumentWorkspace workspace, string file) =>
            workspace.EditConfigurationCurrent ? workspace.Contracts?.LensCounts(file, workspace._references, enabled) ?? [] : [];
    }

    internal JsonArray CodeActions(string uri, int startLine, int startCharacter, int endLine, int endCharacter)
    {
        var key = DocumentSnapshot.Key(uri);
        JsonArray actions = [];
        if (
            !EditConfigurationCurrent
            || !_documents.TryGetValue(key, out var document)
            || !_outlines.TryGetValue(key, out var outline)
            || outline.Text != document.Text
        )
            return actions;

        var positions = new SourcePositions(document.Text);
        if (
            positions.Offset(startLine, startCharacter) is not { } start
            || positions.Offset(endLine, endCharacter) is not { } end
        )
            return actions;
        if (_catalog is not null && _catalog.Current())
            foreach (var call in outline.ImportFixes)
                if (start <= call.Span.Start + call.Span.Length && end >= call.Span.Start)
                    actions.Add(
                        (JsonNode)
                            new JsonObject
                            {
                                ["title"] = "Import CLR method for " + call.Key,
                                ["kind"] = "quickfix",
                                ["command"] = new JsonObject
                                {
                                    ["title"] = "Import CLR method",
                                    ["command"] = "dotprolog.importClrMethod",
                                    ["arguments"] = new JsonArray(uri, document.Version, call.Key.Name, call.Key.Arity),
                                },
                            }
                    );
        foreach (var fix in outline.ResultFixes)
            if (fix.Intersects(start, end))
                actions.Add((JsonNode)fix.Action(_documents, key, positions));
        return actions;
    }

    internal JsonObject? PrepareRename(string uri, int line, int character)
    {
        if (!EditConfigurationCurrent)
            return null;
        var key = DocumentSnapshot.Key(uri);
        return Contracts is { } index && index.Contains(key)
            ? index.PrepareRename(key, line, character)
            : DocumentRename.Prepare(_outlines, _references, uri, line, character);
    }

    internal JsonObject Rename(string uri, int line, int character, string newName)
    {
        if (!EditConfigurationCurrent)
            throw new AnalysisRequestException(-32803, "Project reevaluation failed; repair the project before rename.");
        var key = DocumentSnapshot.Key(uri);
        return Contracts is { } index && index.Contains(key)
            ? index.Rename(_documents, key, line, character, newName)
            : DocumentRename.Rename(_outlines, _references, _documents, uri, line, character, newName);
    }

    internal JsonArray Symbols(string uri, bool hierarchical)
    {
        var key = DocumentSnapshot.Key(uri);
        return Contracts is { } index && index.Contains(key)
            ? index.Symbols(key, uri, hierarchical)
            : DocumentSymbols.Convert(uri, _outlines.GetValueOrDefault(key), hierarchical);
    }

    private ContractIndex? Contracts => project is null ? null : _analyses.GetValueOrDefault(project.ProjectPath)?.Contracts;

    internal JsonArray Completion(string uri, int line, int character, bool snippets = false, bool argumentTrigger = false)
    {
        var key = DocumentSnapshot.Key(uri);
        var contracts = Contracts;
        if (contracts?.Contains(key) == true && argumentTrigger)
            return [];
        var references = CurrentReferences;
        return contracts?.Completion(key, line, character, references)
            ?? DocumentCompletion.Convert(
                _outlines.GetValueOrDefault(key),
                key,
                line,
                character,
                contracts,
                references,
                snippets,
                argumentTrigger
            );
    }

    internal JsonArray Definition(string uri, int line, int character, bool links)
    {
        var key = DocumentSnapshot.Key(uri);
        var outline = _outlines.GetValueOrDefault(key);
        return Contracts?.Definition(key, line, character, links, outline)
            ?? DocumentDefinitions.Convert(outline, _outlines, line, character, links);
    }

    internal JsonObject? SignatureHelp(string uri, int line, int character, bool labelOffsets = false)
    {
        var key = DocumentSnapshot.Key(uri);
        return Contracts is { } contracts && !contracts.Contains(key) && _outlines.TryGetValue(key, out var outline)
            ? DocumentSignatureHelp.Convert(outline, key, contracts, CurrentReferences, line, character, labelOffsets)
            : null;
    }

    internal JsonArray References(string uri, int line, int character, bool includeDeclaration)
    {
        var key = DocumentSnapshot.Key(uri);
        var outline = _outlines.GetValueOrDefault(key);
        return Contracts?.References(key, line, character, includeDeclaration, _references, outline)
            ?? _references.Find(outline, line, character, includeDeclaration);
    }

    internal JsonObject? Hover(string uri, int line, int character, bool markdown)
    {
        var key = DocumentSnapshot.Key(uri);
        var contracts = Contracts;
        var references = CurrentReferences;
        if (contracts?.Contains(key) == true && contracts.Hover(key, line, character, markdown, references) is { } hover)
            return hover;
        if (!_outlines.TryGetValue(key, out var outline))
            return null;
        var positions = outline.Positions;
        if (positions.Offset(line, character) is not { } offset)
            return null;
        return contracts?.Hovers.Predicate(outline, positions, offset, markdown, references)
            ?? contracts?.ConstructorHover(outline, positions, offset, markdown, references)
            ?? DocumentHover.Convert(outline, positions, offset, markdown);
    }

    internal DocumentWorkspace Fork()
    {
        var copy = new DocumentWorkspace(mode, project);
        foreach (var item in _documents)
            copy._documents.Add(item.Key, item.Value);
        foreach (var item in _analyses)
            copy._analyses.Add(item.Key, item.Value);
        copy._published = new Dictionary<string, DiagnosticPublication>(_published, DocumentSnapshot.KeyComparer);
        copy._outlines = new Dictionary<string, SourceOutline>(_outlines, DocumentSnapshot.KeyComparer);
        copy._references = _references;
        copy._catalog = _catalog;
        copy.EditConfigurationCurrent = EditConfigurationCurrent;
        return copy;
    }

    internal IReadOnlyList<DiagnosticPublication> AnalyzeSnapshot(
        IReadOnlyList<DocumentSnapshot> documents,
        IReadOnlyList<string> diskChanges,
        ProjectConfiguration? configuration,
        CancellationToken cancellationToken
    )
    {
        _analysisCancellation = cancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        Dictionary<string, DocumentSnapshot> next = new(DocumentSnapshot.KeyComparer);
        foreach (var document in documents)
            next[DocumentSnapshot.Key(document.Uri)] = document;
        HashSet<string> changed = new(DocumentSnapshot.KeyComparer);
        foreach (var item in _documents)
            if (!next.TryGetValue(item.Key, out var document) || document != item.Value)
                changed.Add(item.Key);
        foreach (var item in next)
            if (!_documents.TryGetValue(item.Key, out var document) || document != item.Value)
                changed.Add(item.Key);
        foreach (var uri in diskChanges)
            if (new Uri(uri).IsFile && !next.ContainsKey(DocumentSnapshot.Key(uri)))
                changed.Add(DocumentSnapshot.Key(uri));
        foreach (var key in _documents.Keys)
            if (!next.ContainsKey(key))
                _analyses.Remove(key);
        _documents.Clear();
        foreach (var item in next)
            _documents.Add(item.Key, item.Value);
        if (configuration is not null && (project is null || !project.HasSameAnalysisSettings(configuration)))
        {
            project = configuration;
            _catalog = null;
            _analyses.Clear();
            changed.UnionWith(next.Keys);
        }
        Reanalyze(changed);
        cancellationToken.ThrowIfCancellationRequested();
        return Publications();
    }

    internal IReadOnlyList<DiagnosticPublication> StartProject()
    {
        if (project is null || _analyses.ContainsKey(project.ProjectPath))
            return [];
        Reanalyze([]);
        return Publications();
    }

    internal IReadOnlyList<DiagnosticPublication> ReplaceProject(ProjectConfiguration configuration)
    {
        // Stage a complete analysis before publishing or discarding the previous configuration.
        var previousCatalog = _catalog;
        _catalog = null;
        var previousProject = project;
        var previousAnalyses = _analyses;
        project = configuration;
        _analyses = new Dictionary<string, WorkspaceAnalysis>(DocumentSnapshot.KeyComparer);
        try
        {
            Reanalyze(new HashSet<string>(_documents.Keys, DocumentSnapshot.KeyComparer));
            return Publications();
        }
        catch
        {
            _catalog = previousCatalog;
            project = previousProject;
            _analyses = previousAnalyses;
            throw;
        }
    }

    internal bool IsNewer(string uri, int version) =>
        _documents.TryGetValue(DocumentSnapshot.Key(uri), out var document) && version > document.Version;

    internal IReadOnlyList<DiagnosticPublication> Update(DocumentSnapshot document)
    {
        var key = DocumentSnapshot.Key(document.Uri);
        _documents[key] = document;
        Reanalyze(new HashSet<string>(DocumentSnapshot.KeyComparer) { key });
        return Publications();
    }

    internal IReadOnlyList<DiagnosticPublication> Close(string uri)
    {
        var key = DocumentSnapshot.Key(uri);
        if (!_documents.Remove(key))
            return [];
        _analyses.Remove(key);
        Reanalyze(new HashSet<string>(DocumentSnapshot.KeyComparer) { key });
        return Publications();
    }

    internal IReadOnlyList<DiagnosticPublication> DiskChanged(IEnumerable<string> uris)
    {
        HashSet<string> changed = new(DocumentSnapshot.KeyComparer);
        foreach (var uri in uris)
        {
            var key = DocumentSnapshot.Key(uri);
            // An open document is authoritative even when its on-disk file changes or disappears.
            if (new Uri(uri).IsFile && !_documents.ContainsKey(key))
                changed.Add(key);
        }
        if (changed.Count == 0)
            return [];
        Reanalyze(changed);
        return Publications();
    }

    private void Reanalyze(HashSet<string> changed)
    {
        string[] affected =
        [
            .. _documents.Keys.Where(key =>
                changed.Contains(key) || (_analyses.TryGetValue(key, out var analysis) && analysis.Dependencies.Overlaps(changed))
            ),
        ];
        // Cache disk reads within this update so shared includes have the same source text.
        Dictionary<string, string> disk = new(DocumentSnapshot.KeyComparer);
        foreach (var key in affected)
        {
            _analysisCancellation.ThrowIfCancellationRequested();
            _analyses[key] = Analyze(key, _documents[key], disk);
        }
        if (
            project is not null
            && (!_analyses.TryGetValue(project.ProjectPath, out var previous) || previous.Dependencies.Overlaps(changed))
        )
            _analyses[project.ProjectPath] = AnalyzeProject(project, disk);
    }

    private WorkspaceAnalysis Analyze(string key, DocumentSnapshot document, Dictionary<string, string> disk)
    {
        HashSet<string> dependencies = new(DocumentSnapshot.KeyComparer);
        Dictionary<string, JsonArray> diagnostics = new(DocumentSnapshot.KeyComparer);
        // The client also synchronizes excluded declarations. Keep their overlays for future
        // project changes without treating them as standalone Prolog programs.
        if (
            project is not null
            && (
                key.EndsWith(".dpli", StringComparison.OrdinalIgnoreCase)
                || key.EndsWith(".dplmap", StringComparison.OrdinalIgnoreCase)
                || project.Sources.Contains(key, DocumentSnapshot.KeyComparer)
                || project.Contracts.Contains(key, DocumentSnapshot.KeyComparer)
                || project.Mappings.Contains(key, DocumentSnapshot.KeyComparer)
            )
        )
            return new WorkspaceAnalysis(dependencies, diagnostics, new(DocumentSnapshot.KeyComparer));
        if (!new Uri(document.Uri).IsFile)
        {
            var analysis = DocumentDiagnostics.AnalyzeDocument(document.Text, document.Uri, mode, _analysisCancellation);
            diagnostics[key] = analysis.Diagnostics;
            return new WorkspaceAnalysis(
                dependencies,
                diagnostics,
                new Dictionary<string, SourceOutline>(DocumentSnapshot.KeyComparer) { [key] = analysis.Outline }
            );
        }

        Dictionary<string, string> sources = new(DocumentSnapshot.KeyComparer) { [key] = document.Text };
        var loaded = PrologLintSourceLoader.LoadBounded(
            key,
            document.Text,
            new BytecodeProgram(mode),
            ReadSource,
            null,
            _analysisCancellation
        );
        _analysisCancellation.ThrowIfCancellationRequested();
        Diagnostic[] findings = [.. loaded.Diagnostics.Concat(PrologLinter.AnalyzeProgram([loaded.Source]))];
        foreach ((var path, var text) in sources)
        {
            diagnostics[path] = DocumentDiagnostics.Convert(
                text,
                findings.Where(item => DocumentSnapshot.KeyComparer.Equals(item.FileName, path))
            );
        }
        return new WorkspaceAnalysis(dependencies, diagnostics, Outlines([loaded.Source], sources, mode));

        // Reads no more of a disk file than the include budget allows, so a source cannot make
        // analysis read without limit. Text cut short by the budget is not cached.
        string ReadSource(string path, int limit)
        {
            _analysisCancellation.ThrowIfCancellationRequested();
            // Record failed reads as dependencies too: opening a missing include must repair its parent.
            dependencies.Add(path);
            string text;
            if (_documents.TryGetValue(path, out var overlay))
                text = overlay.Text;
            else if (!disk.TryGetValue(path, out text!))
            {
                text = PrologLintSourceLoader.ReadBounded(path, limit);
                if (text.Length <= limit)
                    disk[path] = text;
            }
            sources[path] = text;
            return text;
        }
    }

    private WorkspaceAnalysis AnalyzeProject(ProjectConfiguration configuration, Dictionary<string, string> disk)
    {
        HashSet<string> dependencies = new(configuration.Sources, DocumentSnapshot.KeyComparer);
        if (configuration.Manifest.Length > 0)
        {
            dependencies.Add(configuration.Manifest);
            if (_catalog?.Current() != true)
                _catalog = ClrCatalog.Read(configuration, _analysisCancellation);
        }
        Dictionary<string, string> sources = new(DocumentSnapshot.KeyComparer);
        List<PrologLintSource> units = [];
        List<Diagnostic> findings = [];
        foreach (var path in configuration.Sources)
        {
            _analysisCancellation.ThrowIfCancellationRequested();
            try
            {
                var loaded = PrologLintSourceLoader.LoadBounded(
                    path,
                    ReadSource(path, int.MaxValue),
                    new BytecodeProgram(configuration.Mode, configuration.Flags),
                    ReadSource,
                    // The project's directory is what was opened and evaluated; an include is followed inside it.
                    Path.GetDirectoryName(configuration.ProjectPath),
                    _analysisCancellation
                );
                units.Add(loaded.Source);
                findings.AddRange(loaded.Diagnostics);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                sources[path] = string.Empty;
                findings.Add(
                    new Diagnostic(
                        LintDiagnosticIds.UnresolvedLintSource,
                        DiagnosticSeverity.Warning,
                        $"Cannot read project source: {exception.Message}",
                        SourceSpan.None,
                        path
                    )
                );
            }
        }
        _analysisCancellation.ThrowIfCancellationRequested();
        // Declarations have their own grammar and must never enter source parsing or include expansion.
        Dictionary<string, string> declarations = new(DocumentSnapshot.KeyComparer);
        foreach (
            var path in configuration
                .Mappings.Concat(configuration.Contracts)
                .Concat(configuration.Selections.Select(s => s.Path))
                .Distinct(DocumentSnapshot.KeyComparer)
        )
        {
            try
            {
                declarations[path] = ReadText(path, int.MaxValue);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                findings.Add(
                    new Diagnostic(
                        LintDiagnosticIds.UnresolvedLintSource,
                        DiagnosticSeverity.Warning,
                        $"Cannot read project declaration: {exception.Message}",
                        SourceSpan.None,
                        path
                    )
                );
            }
        }
        var selectionFiles = configuration.Selections.Select(s => s.Path).ToHashSet(DocumentSnapshot.KeyComparer);
        var parsed = declarations.ToDictionary(
            item => item.Key,
            item =>
                TermReader.ReadProgram(
                    selectionFiles.Contains(item.Key) ? "" : item.Value,
                    item.Key,
                    clauseBoundary: _ => _analysisCancellation.ThrowIfCancellationRequested()
                ),
            DocumentSnapshot.KeyComparer
        );
        var predicates = new ContractPredicates();
        var (options, complete, records) = ProjectContractAnalysis.Analyze(
            configuration,
            parsed,
            declarations,
            units,
            predicates,
            findings,
            _analysisCancellation
        );
        _analysisCancellation.ThrowIfCancellationRequested();
        findings.AddRange(PrologLinter.AnalyzeProgram(units, options));
        var distinctRoles = !declarations.Keys.Any(sources.ContainsKey);
        var contracts = ContractIndex.Create(
            configuration,
            declarations,
            parsed,
            records,
            complete && distinctRoles,
            _analysisCancellation
        );
        var outlines = Outlines(
            units,
            sources,
            configuration.Mode,
            findings.Any(finding => finding.Id == LintDiagnosticIds.UnresolvedLintSource),
            distinctRoles ? predicates : null,
            contracts,
            findings
        );
        Dictionary<string, JsonArray> diagnostics = new(DocumentSnapshot.KeyComparer);
        var byFile = findings.ToLookup(item => item.FileName, DocumentSnapshot.KeyComparer);
        foreach (var path in sources.Keys.Concat(configuration.Mappings).Concat(configuration.Contracts).Concat(selectionFiles))
            diagnostics[path] = DocumentDiagnostics.Convert(
                sources.GetValueOrDefault(path) ?? declarations.GetValueOrDefault(path) ?? string.Empty,
                byFile[path]
            );
        return new WorkspaceAnalysis(dependencies, diagnostics, outlines, contracts);

        string ReadSource(string path, int limit)
        {
            var text = ReadText(path, limit);
            sources[path] = text;
            return text;
        }

        string ReadText(string path, int limit)
        {
            _analysisCancellation.ThrowIfCancellationRequested();
            dependencies.Add(path);
            if (_documents.TryGetValue(path, out var overlay))
                return overlay.Text;
            if (!disk.TryGetValue(path, out var text))
            {
                text = PrologLintSourceLoader.ReadBounded(path, limit);
                if (text.Length <= limit)
                    disk[path] = text;
            }
            return text;
        }
    }

    private Dictionary<string, SourceOutline> Outlines(
        IReadOnlyList<PrologLintSource> units,
        Dictionary<string, string> sources,
        PrologLanguageMode languageMode,
        bool hasAnalysisGaps = false,
        ContractPredicates? predicates = null,
        ContractIndex? contracts = null,
        List<Diagnostic>? findings = null
    )
    {
        var model = PrologLintProgramModel.Build(units);
        var symbols = PrologSourceSymbols.Analyze(model, _analysisCancellation);
        var hovers = PrologBuiltinHovers.Analyze(units, languageMode, _analysisCancellation);
        var completions = PrologCompletionIndex.Create(model, languageMode, predicates?.Imports, _analysisCancellation);
        List<PrologCallSite> unresolvedCalls = [];
        List<(PrologDefinitionSite Site, CompoundTerm Term)>? compounds = contracts is { HasRecordArguments: true } ? [] : null;
        var definitions = PrologSourceDefinitions.Analyze(
            model,
            _analysisCancellation,
            predicates?.Imports,
            unresolvedCalls,
            compounds
        );
        var rename = PrologRenameAnalysis.Create(units, hasAnalysisGaps, _analysisCancellation);
        // Only offer double-quoted string literals when every reading of the file permits them.
        HashSet<string> stringFiles = new(DocumentSnapshot.KeyComparer);
        HashSet<string> otherFiles = new(DocumentSnapshot.KeyComparer);
        if (contracts is not null && project?.Flags.DoubleQuotes == DoubleQuotesMode.String)
            foreach (var unit in units)
            {
                var files = unit.Clauses.Any(clause =>
                    DoubleQuotesLinter.TryDoubleQuotesDirective(clause, out var mode) && mode != DoubleQuotesMode.String
                )
                    ? otherFiles
                    : stringFiles;
                files.Add(unit.FileName);
                if (unit.ClauseFileNames is { } includes)
                    files.UnionWith(includes);
            }
        var outlines = sources.ToDictionary(
            item => item.Key,
            item => new SourceOutline(
                item.Value,
                symbols.Where(symbol => DocumentSnapshot.KeyComparer.Equals(symbol.FileName, item.Key)).ToArray(),
                hovers.Where(hover => DocumentSnapshot.KeyComparer.Equals(hover.FileName, item.Key)).ToArray(),
                PrologCompletionText.Create(item.Value, _analysisCancellation),
                [completions],
                NavigationSites.PhysicalContexts(item.Key, definitions, rename),
                [rename]
            )
            {
                StringLiterals = stringFiles.Contains(item.Key) && !otherFiles.Contains(item.Key),
            },
            DocumentSnapshot.KeyComparer
        );
        if (_catalog is not null && predicates is not null && !hasAnalysisGaps)
            foreach (var call in unresolvedCalls)
                if (
                    !call.Grammar
                    && call.Goal?.Arity == call.Predicate.Arity
                    // A known name with the wrong arity belongs to the existing result diagnostics.
                    && !predicates.Imports.Keys.Any(key => key.Name == call.Predicate.Name)
                    && outlines.TryGetValue(call.FileName, out var file)
                    && file.Definitions.Count == 1
                )
                    file.ImportFixes.Add((call.Range, call.Predicate));
        if (contracts is not null && predicates is not null)
        {
            contracts.AddExports(predicates.Exports);
            contracts.Methods = predicates.Methods;
            if (contracts.DeclarationsComplete)
                contracts.Hovers.AddFields(predicates, _analysisCancellation);
            if (findings is not null && unresolvedCalls.Count > 0)
                PrologContractLinter.AddCallDiagnostics(
                    model,
                    unresolvedCalls,
                    predicates.Methods,
                    file => outlines.GetValueOrDefault(file)?.Definitions.Count ?? 0,
                    findings,
                    _analysisCancellation,
                    contracts.DeclarationsComplete
                    && !hasAnalysisGaps
                    && !findings.Any(d => d.Severity == DiagnosticSeverity.Error)
                        ? new ResultArgumentFix.Collector(outlines, _analysisCancellation).Collect
                        : null
                );
            var bindings = predicates.Declarations(model, units, definitions, contracts.Hovers, _analysisCancellation).ToArray();
            contracts.AddPredicateOutlines(outlines, bindings);
            if (compounds is not null)
                contracts.AddConstructors(outlines, compounds, bindings, predicates, _analysisCancellation);
        }
        return outlines;
    }

    private List<DiagnosticPublication> Publications()
    {
        _outlines = new Dictionary<string, SourceOutline>(DocumentSnapshot.KeyComparer);
        Dictionary<string, JsonArray> merged = new(DocumentSnapshot.KeyComparer);
        HashSet<string> covered = new(DocumentSnapshot.KeyComparer);
        string[] keys = [.. _analyses.Keys.Order(StringComparer.Ordinal)];
        // Analyze included buffers in their including context, not again with default operators.
        foreach (
            var key in keys.Where(key =>
                !_analyses.Any(other =>
                    !DocumentSnapshot.KeyComparer.Equals(other.Key, key) && other.Value.Dependencies.Contains(key)
                )
            )
        )
            AddRoot(key);
        // A cycle has no parentless root. Choose a deterministic representative for each remaining component.
        foreach (var key in keys)
            if (!covered.Contains(key))
                AddRoot(key);

        _references = ReferenceIndex.Create(_outlines, _analysisCancellation);
        Dictionary<string, DiagnosticPublication> next = new(DocumentSnapshot.KeyComparer);
        foreach ((var key, var diagnostics) in merged)
        {
            _documents.TryGetValue(key, out var document);
            next[key] = new DiagnosticPublication(document?.Uri ?? new Uri(key).AbsoluteUri, document?.Version, diagnostics);
        }
        List<DiagnosticPublication> changes = [];
        foreach ((var key, var publication) in next)
        {
            if (
                !_published.TryGetValue(key, out var previous)
                || previous.Uri != publication.Uri
                || previous.Version != publication.Version
                || !JsonNode.DeepEquals(previous.Diagnostics, publication.Diagnostics)
            )
                changes.Add(publication);
        }
        foreach ((var key, var previous) in _published)
            if (!next.ContainsKey(key))
                changes.Add(new DiagnosticPublication(previous.Uri, null, []));
        _published = next;
        return changes;

        void AddRoot(string key)
        {
            covered.Add(key);
            var analysis = _analyses[key];
            covered.UnionWith(analysis.Dependencies);
            foreach (var (path, outline) in analysis.Outlines)
            {
                _outlines[path] = _outlines.TryGetValue(path, out var previous)
                    ? new SourceOutline(
                        outline.Text,
                        previous.Symbols.Concat(outline.Symbols).Distinct().ToArray(),
                        previous.Hovers.Concat(outline.Hovers).Distinct().ToArray(),
                        outline.CompletionText,
                        previous.Completions.Concat(outline.Completions).Distinct().ToArray(),
                        previous.Definitions.Concat(outline.Definitions).ToArray(),
                        previous.Renames.Concat(outline.Renames).Distinct().ToArray()
                    )
                    : outline;
            }
            foreach ((var path, var diagnostics) in analysis.Diagnostics)
            {
                if (!merged.TryGetValue(path, out var combined))
                {
                    combined = [];
                    merged[path] = combined;
                }
                foreach (var diagnostic in diagnostics)
                    if (!combined.Any(existing => JsonNode.DeepEquals(existing, diagnostic)))
                        combined.Add(diagnostic?.DeepClone());
            }
        }
    }
}
